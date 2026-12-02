using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>外部轮播图：按 556:44 居中裁剪、1200px 宽输出 PNG，并提供交叉淡化用的当前图。</summary>
public sealed class PhotoService(IConfigService config, Dispatcher dispatcher) : IPhotoService
{
    private readonly DispatcherTimer _timer = new(TimeSpan.FromSeconds(config.PhotoInterval), DispatcherPriority.Background, OnTick, dispatcher);
    private string[] _files = [];
    private int _index;

    public event EventHandler? Changed;

    public bool Enabled { get; private set; }
    public bool HasPhotos => _files.Length > 0;
    public int Count => _files.Length;

    public ImageSource? CurrentImage
    {
        get
        {
            if (!HasPhotos)
            {
                return null;
            }

            try
            {
                BitmapImage image = new();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(_files[_index % _files.Length], UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }
    }

    public string PhotoDirectory => Path.Combine(AppContext.BaseDirectory, AppConstants.PhotoFolder);

    public void Scan()
    {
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

        Changed?.Invoke(this, EventArgs.Empty);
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
        config.SetPhotos(enabled);
        if (enabled)
        {
            _timer.Interval = TimeSpan.FromSeconds(config.PhotoInterval);
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetInterval(int seconds)
    {
        config.SetPhotoInterval(seconds);
        _timer.Interval = TimeSpan.FromSeconds(config.PhotoInterval);
    }

    public void Next()
    {
        if (!HasPhotos)
        {
            return;
        }

        _index = (_index + 1) % _files.Length;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<int> UploadAsync(IEnumerable<string> files)
    {
        int saved = 0;
        Directory.CreateDirectory(PhotoDirectory);

        foreach (string file in files)
        {
            try
            {
                string target = Path.Combine(PhotoDirectory, $"{NextIndex():D2}.png");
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
    // 556:44 是裁剪比例；输出固定 1200px 宽，保持同一张底图的读数对比度。
    private static void CropAndSave(string source, string target)
    {
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(source, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();

        const double ratio = 556.0 / 44.0;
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

        int x = Math.Max(0, (bitmap.PixelWidth - cropWidth) / 2);
        int y = Math.Max(0, (bitmap.PixelHeight - cropHeight) / 2);
        CroppedBitmap cropped = new(bitmap, new Int32Rect(x, y, cropWidth, cropHeight));
        TransformedBitmap scaled = new(cropped, new ScaleTransform(
            1200.0 / cropWidth, 95.0 / cropHeight));

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(scaled));
        using FileStream stream = File.Create(target);
        encoder.Save(stream);
    }

    private int NextIndex()
    {
        int index = 1;
        while (File.Exists(Path.Combine(PhotoDirectory, $"{index:D2}.png")))
        {
            index++;
        }

        return index;
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        if (sender is PhotoService service && service.Enabled)
        {
            service.Next();
        }
    }
}
