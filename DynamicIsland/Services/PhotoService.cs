using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>外部轮播图：按满列比例居中裁剪、1200px 宽输出 PNG，并提供交叉淡化用的当前图。</summary>
public sealed class PhotoService : IPhotoService
{
    private readonly IConfigService _config;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private string[] _files = [];
    private int _index;
    // 解码代次：慢图解码完成时若已切换到下一张，直接丢弃，不覆盖当前图。
    private int _decodeGeneration;
    private ImageSource? _currentImage;

    // ==== 构造 ====
    // 定时器回调必须在构造期绑定为实例方法：字段初始化器不能引用实例方法，
    // 而旧的静态 OnTick 靠 sender 反推服务——Tick 的 sender 其实是 DispatcherTimer 本身，
    // 该判断恒为 false，导致自动轮换从未推进索引（只有手动「下一张图片」能切图）。
    public PhotoService(IConfigService config, Dispatcher dispatcher)
    {
        _config = config;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(
            TimeSpan.FromSeconds(config.PhotoInterval), DispatcherPriority.Background, OnTick, dispatcher);
    }

    public event EventHandler? Changed;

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
            string name = Path.GetFileName(path).TrimEnd(".png").ToString();
            return string.IsNullOrEmpty(name) ? index.ToString() : name;
        })
        .ToArray();

    /// <summary>已解码的当前图（冻结）；后台解码完成后通过 Changed 通知刷新。</summary>
    public ImageSource? CurrentImage => _currentImage;

    public string PhotoDirectory => Path.Combine(AppContext.BaseDirectory, AppConstants.PhotoFolder);

    public void Scan()
    {
        bool wasEnabled = Enabled;
        try
        {
            Directory.CreateDirectory(PhotoDirectory);
            _files = Directory.GetFiles(PhotoDirectory, "*.png")
                .OrderBy(path => path, StringComparer.Ordinal)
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
            _timer.Stop();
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

    /// <summary>只控制定时推进；关闭后图片模式、当前图片和手动「下一张」仍保持可用。</summary>
    public void SetAutoRotation(bool enabled)
    {
        _config.SetPhotoAutoRotation(enabled);
        SyncAutoRotation();
    }

    private void SyncAutoRotation()
    {
        if (Enabled && HasPhotos && _config.PhotoAutoRotation)
        {
            _timer.Interval = TimeSpan.FromSeconds(_config.PhotoInterval);
            _timer.Start();
        }
        else
        {
            _timer.Stop();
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

        // 先扫一次目录确定起始编号，上传过程中递增，避免每张图都重扫目录。
        int index = 1;
        while (File.Exists(Path.Combine(PhotoDirectory, $"{index:D2}.png")))
        {
            index++;
        }

        foreach (string file in files)
        {
            try
            {
                string target = Path.Combine(PhotoDirectory, $"{index:D2}.png");
                index++;
                await Task.Run(() => CropAndSave(file, target));
                saved++;
            }
            catch
            {
                // 单张失败不影响其余图片。
            }
        }

        Scan();
        return saved;
    }

    // ==== 裁剪 ====
    // 按面板实际宽高比裁剪并等比缩放：面板贴图时既不拉伸也不被 UniformToFill 二次裁切。
    private static void CropAndSave(string source, string target)
    {
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(source, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();

        double ratio = AppConstants.PhotoPanelAspect;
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
        if (Enabled)
        {
            Next();
        }
    }
}
