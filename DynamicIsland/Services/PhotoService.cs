using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;
using MonitorModule;

namespace DynamicIsland.Services;

/// <summary>外部轮播图：按满列比例居中裁剪、1200px 宽输出 PNG，并提供交叉淡化用的当前图。</summary>
public sealed class PhotoService : IPhotoService
{
    private readonly IConfigService _config;
    private readonly ISamplingService _sampling;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    // 文件夹变化防抖：一次改名/保存会连发多个事件，合并成一次同步再通知。
    private readonly DispatcherTimer _syncDebounce;
    private FileSystemWatcher? _watcher;
    private bool _uploading;
    // 冻结原因按位记录：隐藏与禁用自动轮换互不覆盖，统一控制定时器，避免两套启停逻辑。
    private FreezeReason _freezeReasons;
    private string[] _files = [];
    private int _index;
    // 解码代次：慢图解码完成时若已切换到下一张，直接丢弃，不覆盖当前图。
    private int _decodeGeneration;
    private ImageSource? _currentImage;

    [Flags]
    private enum FreezeReason
    {
        None = 0,
        Hidden = 1,
        AutoRotation = 2,
    }

    private bool IsFrozen => _freezeReasons != FreezeReason.None;
    private bool IsHiddenFrozen => (_freezeReasons & FreezeReason.Hidden) != 0;

    private static FreezeReason ToMask(PhotoFreezeReason reason) => reason switch
    {
        PhotoFreezeReason.Hidden => FreezeReason.Hidden,
        _ => FreezeReason.AutoRotation,
    };

    // 文件排序：纯数字文件名按数值比较，保证 100.png 排在 99.png 之后而不是按字符串落到 10.png 与 11.png 之间；
    // 其余文件名（用户自行放入的）仍按 Ordinal 排序。
    private static readonly IComparer<string> PhotoPathComparer = Comparer<string>.Create(ComparePhotoPath);

    private static int ComparePhotoPath(string left, string right)
    {
        string leftName = Path.GetFileNameWithoutExtension(left);
        string rightName = Path.GetFileNameWithoutExtension(right);
        bool leftNumeric = int.TryParse(leftName, NumberStyles.None, CultureInfo.InvariantCulture, out int leftIndex);
        bool rightNumeric = int.TryParse(rightName, NumberStyles.None, CultureInfo.InvariantCulture, out int rightIndex);
        if (leftNumeric && rightNumeric)
        {
            return leftIndex.CompareTo(rightIndex);
        }

        return StringComparer.Ordinal.Compare(left, right);
    }

    // ==== 构造 ====
    // 定时器回调必须在构造期绑定为实例方法：字段初始化器不能引用实例方法，
    // 而旧的静态 OnTick 靠 sender 反推服务——Tick 的 sender 其实是 DispatcherTimer 本身，
    // 该判断恒为 false，导致自动轮换从未推进索引（只有手动「下一张图片」能切图）。
    public PhotoService(IConfigService config, ISamplingService sampling, Dispatcher dispatcher)
    {
        _config = config;
        _sampling = sampling;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(
            TimeSpan.FromSeconds(config.PhotoInterval), DispatcherPriority.Background, OnTick, dispatcher);
        _syncDebounce = new DispatcherTimer(
            TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, OnSyncDebounce, dispatcher);
        // 配置已禁用自动轮换时从启动起就冻结定时推进；仍正常解码并显示当前图。
        if (!config.PhotoAutoRotation)
        {
            _freezeReasons |= FreezeReason.AutoRotation;
        }

        EnsureWatcher();
    }

    public event EventHandler? Changed;
    public event EventHandler? FilesChanged;

    public bool Enabled { get; private set; }
    public bool HasPhotos => _files.Length > 0;
    public int Count => _files.Length;
    public int CurrentIndex => HasPhotos ? _index : -1;

    /// <summary>
    /// 轮换图展示名：取文件名去掉末尾 .png，结果为空（如文件名本身是 "png.png"）时退化为显示目录索引。
    /// 顺序与目录序号一致，供「选择轮换图」菜单使用。
    /// </summary>
    public IReadOnlyList<string> PhotoNames => _files
        .Select((path, index) =>
        {
            // 必须用 GetFileNameWithoutExtension：TrimEnd(".png") 会把文件名末尾的 p/n/g/. 一并裁掉。
            string name = Path.GetFileNameWithoutExtension(path);
            return string.IsNullOrEmpty(name) ? index.ToString(CultureInfo.InvariantCulture) : name;
        })
        .ToArray();

    /// <summary>已解码的当前图（冻结）；后台解码完成后通过 Changed 通知刷新。</summary>
    public ImageSource? CurrentImage => _currentImage;

    public string PhotoDirectory => Path.Combine(AppContext.BaseDirectory, AppConstants.PhotoFolder);

    public void Scan()
    {
        bool wasEnabled = Enabled;
        EnsureWatcher();
        try
        {
            Directory.CreateDirectory(PhotoDirectory);
            _files = Directory.GetFiles(PhotoDirectory, "*.png")
                .OrderBy(path => path, PhotoPathComparer)
                .ToArray();
        }
        catch
        {
            _files = [];
        }

        if (_files.Length == 0)
        {
            _index = 0;
            Enabled = false;
            SyncAutoRotation();
        }
        else if (_index >= _files.Length)
        {
            _index = 0;
        }

        DecodeCurrent();

        // 图片被删空或被读空时要主动通知：否则调用方仍以为在轮换，主题锁定也不会解除。
        if (wasEnabled && !Enabled)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// 重新扫描轮换图目录，使程序外对图片的重命名/增删能被感知。
    /// 文件名列表变化时「选择轮换图」菜单才能拿到真实存在的路径；
    /// 仅当当前图对应文件发生变化时才重新解码，避免无谓的重复解码。
    /// 由文件变化通知的防抖回调调用，不直接对 UI 暴露。
    /// </summary>
    public void SyncFiles()
    {
        string? previousCurrent = HasPhotos && _index < _files.Length ? _files[_index] : null;
        bool wasEnabled = Enabled;

        try
        {
            Directory.CreateDirectory(PhotoDirectory);
            _files = Directory.GetFiles(PhotoDirectory, "*.png")
                .OrderBy(path => path, PhotoPathComparer)
                .ToArray();
        }
        catch
        {
            _files = [];
        }

        if (_files.Length == 0)
        {
            _index = 0;
            Enabled = false;
            SyncAutoRotation();
            if (wasEnabled)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        // 目录被重新放入图片：用户此前启用了轮换（配置仍为 true）但服务因空目录自停，
        // 这里自动恢复，并通过已有的 Changed 事件通知界面重新锁定主题、刷新面板。
        if (_config.Photos && !Enabled)
        {
            SetEnabled(true);
            return;
        }

        if (_index >= _files.Length)
        {
            _index = 0;
        }

        // 当前项文件被改名/替换后才重新解码；无变化时保持已解码的当前图不动。
        string current = _files[_index];
        if (!string.Equals(previousCurrent, current, StringComparison.Ordinal))
        {
            DecodeCurrent();
        }
    }

    // ==== 文件夹变化监视 ====
    // 目录可能在构造后才被创建，故采用惰性初始化，在首次需要时再挂监视器。
    private void EnsureWatcher()
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(PhotoDirectory);
            FileSystemWatcher watcher = new(PhotoDirectory, "*.png")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            };
            watcher.Created += OnFolderChanged;
            watcher.Changed += OnFolderChanged;
            watcher.Deleted += OnFolderChanged;
            watcher.Renamed += OnFolderChanged;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch
        {
            // 目录不可创建/监视时静默降级：上传完成时的 Scan() 仍会刷新文件列表。
        }
    }

    private void OnFolderChanged(object sender, FileSystemEventArgs e)
    {
        // FileSystemWatcher 回调在后台线程，切回 UI 线程做防抖合并；
        // _uploading 只在 UI 线程的防抖回调里读取，避免跨线程访问。
        _dispatcher.InvokeAsync(() =>
        {
            _syncDebounce.Stop();
            _syncDebounce.Start();
        });
    }

    private void OnSyncDebounce(object? sender, EventArgs e)
    {
        _syncDebounce.Stop();
        if (_uploading)
        {
            return;
        }

        SyncFiles();
        FilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        _syncDebounce.Stop();
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnFolderChanged;
            _watcher.Changed -= OnFolderChanged;
            _watcher.Deleted -= OnFolderChanged;
            _watcher.Renamed -= OnFolderChanged;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled && !HasPhotos)
        {
            Scan();
            if (!HasPhotos)
            {
                Enabled = false;
                return;
            }
        }

        Enabled = enabled;
        _config.SetPhotos(enabled);
        SyncAutoRotation();

        if (enabled)
        {
            DecodeCurrent();
        }
        else
        {
            // 关闭时只通知状态变化，不重新解码图片。
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetInterval(int seconds)
    {
        _config.SetPhotoInterval(seconds);
        SyncAutoRotation();
    }

    private void SyncAutoRotation()
    {
        // 定时器的唯一启停入口：冻结原因（隐藏/禁用自动轮换）与可用状态都收敛到此判断。
        if (!IsFrozen && Enabled && HasPhotos)
        {
            _timer.Interval = TimeSpan.FromSeconds(_config.PhotoInterval);
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    public void Freeze(PhotoFreezeReason reason)
    {
        FreezeReason mask = ToMask(reason);
        if ((_freezeReasons & mask) != 0)
        {
            return;
        }

        _freezeReasons |= mask;
        SyncAutoRotation();
        if (reason == PhotoFreezeReason.Hidden)
        {
            _syncDebounce.Stop();
            // 让冻结期间在途的解码结果直接作废，避免隐藏后还回 UI 线程写图。
            _decodeGeneration++;
        }
    }

    public void Resume(PhotoFreezeReason reason)
    {
        FreezeReason mask = ToMask(reason);
        if ((_freezeReasons & mask) == 0)
        {
            return;
        }

        _freezeReasons &= ~mask;
        SyncAutoRotation();
        if (reason == PhotoFreezeReason.Hidden && Enabled && HasPhotos)
        {
            // 隐藏期间文件可能被替换、删空或重新放入，恢复后按当前状态补一次解码。
            DecodeCurrent();
        }
    }

    /// <summary>
    /// 按目录序号直接切换到指定轮换图；序号越界时忽略，避免误点菜单项导致索引错位。
    /// </summary>
    public void Select(int index)
    {
        if (!HasPhotos || index < 0 || index >= _files.Length || index == _index)
        {
            return;
        }

        _index = index;
        DecodeCurrent();
    }

    /// <summary>
    /// 切换到下一张轮换图：定时轮换共用这一个入口。
    /// 随机轮换开启时从其余图片中随机取一张（多图时避开当前图），否则按目录顺序推进。
    /// </summary>
    public void Next()
    {
        if (!HasPhotos)
        {
            return;
        }

        if (_config.PhotoRandom && _files.Length > 1)
        {
            // 在剩余 N-1 张里随机取一个偏移再加一，既避开当前图也不会停留在同一张。
            _index = (_index + 1 + Random.Shared.Next(_files.Length - 1)) % _files.Length;
        }
        else
        {
            _index = (_index + 1) % _files.Length;
        }

        DecodeCurrent();
    }

    public async Task<int> UploadAsync(IEnumerable<string> files)
    {
        int saved = 0;
        Directory.CreateDirectory(PhotoDirectory);
        EnsureWatcher();

        // 上传期间忽略文件监视事件：写文件会连发 Created/Changed，
        // 由方法末尾的 Scan() 统一刷新，避免防抖计时器与上传流程互相争抢。
        _uploading = true;
        try
        {
            // 先扫一次目录确定起始编号，上传过程中递增，避免每张图都重扫目录。
            int index = 1;
            while (File.Exists(Path.Combine(PhotoDirectory, $"{index:D2}.png")))
            {
                index++;
            }

            // 面板比例取决于硬件满列数：无电池机器少一列，裁剪比例必须与之一致。
            bool hasBattery = _sampling.GetBattery().Percent.HasValue;
            foreach (string file in files)
            {
                try
                {
                    string target = Path.Combine(PhotoDirectory, $"{index:D2}.png");
                    index++;
                    await Task.Run(() => CropAndSave(file, target, hasBattery));
                    saved++;
                }
                catch
                {
                    // 单张失败不影响其余图片。
                }
            }
        }
        finally
        {
            _uploading = false;
        }

        Scan();
        return saved;
    }

    // ==== 裁剪 ====
    // 按面板实际宽高比裁剪并等比缩放：面板贴图时既不拉伸也不被 UniformToFill 二次裁切。
    private static void CropAndSave(string source, string target, bool hasBattery)
    {
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(source, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();

        double ratio = AppConstants.PhotoPanelAspect(hasBattery);
        double sourceRatio = (double)bitmap.PixelWidth / bitmap.PixelHeight;
        int cropWidth;
        int cropHeight;
        if (sourceRatio > ratio)
        {
            cropHeight = bitmap.PixelHeight;
            cropWidth = (int)Math.Round(cropHeight * ratio);
        }
        else
        {
            cropWidth = bitmap.PixelWidth;
            cropHeight = (int)Math.Round(cropWidth / ratio);
        }

        cropWidth = Math.Max(1, cropWidth);
        cropHeight = Math.Max(1, cropHeight);
        int x = Math.Max(0, (bitmap.PixelWidth - cropWidth) / 2);
        int y = Math.Max(0, (bitmap.PixelHeight - cropHeight) / 2);
        CroppedBitmap cropped = new(bitmap, new Int32Rect(x, y, cropWidth, cropHeight));

        // 输出高度由同一比例推导，避免比例常量写死后与实际面板脱节。
        int outputWidth = (int)Math.Round(AppConstants.PhotoOutputWidth);
        int outputHeight = Math.Max(1, (int)Math.Round(outputWidth / ratio));
        TransformedBitmap scaled = new(cropped, new ScaleTransform(
            (double)outputWidth / cropWidth, (double)outputHeight / cropHeight));

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(scaled));
        using FileStream stream = File.Create(target);
        encoder.Save(stream);
    }

    // ==== 异步解码 ====
    // 解码在后台线程执行，完成后回到 UI 线程发布 Changed；UI 线程不再同步承担图片解码。
    private void DecodeCurrent()
    {
        int generation = ++_decodeGeneration;
        if (!HasPhotos)
        {
            _currentImage = null;
            _dispatcher.InvokeAsync(() => Changed?.Invoke(this, EventArgs.Empty));
            return;
        }

        // 隐藏冻结期间不启动解码（禁用自动轮换只停定时推进，仍允许显示与手动切换）。
        if (IsHiddenFrozen)
        {
            return;
        }

        string path = _files[_index % _files.Length];
        _ = Task.Run(async () =>
        {
            ImageSource? image = TryLoadFrozen(path);

            // 代次校验与赋值都回到 UI 线程：既避免 _currentImage 跨线程写，
            // 也保证慢图解码完成时若已切到下一张就直接丢弃，不会覆盖当前图。
            await _dispatcher.InvokeAsync(() =>
            {
                if (generation != _decodeGeneration)
                {
                    return;
                }

                _currentImage = image;
                Changed?.Invoke(this, EventArgs.Empty);
            });
        });
    }

    private static ImageSource? TryLoadFrozen(string path)
    {
        try
        {
            BitmapImage image = new();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 定时回调：与右键「下一张图片」共用 Next()，只多一层 Enabled 保护。
    /// sender 是 DispatcherTimer 自身，不能再像旧实现那样从 sender 反推服务实例。
    /// </summary>
    private void OnTick(object? sender, EventArgs e)
    {
        if (Enabled && !IsFrozen)
        {
            Next();
        }
    }
}
