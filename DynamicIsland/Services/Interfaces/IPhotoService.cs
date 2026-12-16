using System.Windows.Media;

namespace DynamicIsland.Services.Interfaces;

/// <summary>外部轮播图服务：扫描、切换、上传与交叉淡化使用。</summary>
public interface IPhotoService
{
    bool Enabled { get; }
    bool HasPhotos { get; }
    int Count { get; }
    /// <summary>当前轮换图的目录序号，供「选择轮换图」标记当前项。</summary>
    int CurrentIndex { get; }
    /// <summary>全部轮换图的展示名（文件名去掉末尾 .png，空则回退为目录索引），顺序与目录序号一致。</summary>
    IReadOnlyList<string> PhotoNames { get; }
    ImageSource? CurrentImage { get; }
    event EventHandler? Changed;
    void Scan();
    void SetEnabled(bool enabled);
    void SetInterval(int seconds);
    void SetAutoRotation(bool enabled);
    /// <summary>按目录序号直接切换到指定轮换图。</summary>
    void Select(int index);
    void Next();
    Task<int> UploadAsync(IEnumerable<string> files);
}
