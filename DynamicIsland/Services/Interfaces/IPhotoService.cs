using System.Windows.Media;

namespace DynamicIsland.Services.Interfaces;

/// <summary>外部轮播图服务：扫描、切换、上传与交叉淡化使用。</summary>
public interface IPhotoService
{
    bool Enabled { get; }
    bool HasPhotos { get; }
    int Count { get; }
    ImageSource? CurrentImage { get; }
    event EventHandler? Changed;
    void Scan();
    void SetEnabled(bool enabled);
    void SetInterval(int seconds);
    void SetAutoRotation(bool enabled);
    void Next();
    Task<int> UploadAsync(IEnumerable<string> files);
}
