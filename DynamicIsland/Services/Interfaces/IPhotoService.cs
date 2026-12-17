using System.Windows.Media;

namespace DynamicIsland.Services.Interfaces;

/// <summary>外部轮播图服务：扫描、切换、上传与交叉淡化使用。</summary>
public interface IPhotoService : IDisposable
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
    /// <summary>轮换图文件夹内容（新增/删除/重命名）发生变化时触发。</summary>
    event EventHandler? FilesChanged;
    void Scan();
    /// <summary>
    /// 重新扫描文件名列表，使程序外对轮换图的重命名/增删能被感知；
    /// 仅当当前图路径变化时重新解码，供文件变化通知内部调用。
    /// </summary>
    void SyncFiles();
    void SetEnabled(bool enabled);
    void SetInterval(int seconds);
    void SetAutoRotation(bool enabled);
    /// <summary>
    /// 冻结轮换：停在当前图片，不推进索引、不启动解码；供灵动岛隐藏（收起为托盘）时省掉后台开销。
    /// </summary>
    void Freeze();
    /// <summary>解除冻结：按当前启用状态与配置恢复自动轮换，并补解冻期间错过的解码。</summary>
    void Resume();
    /// <summary>按目录序号直接切换到指定轮换图。</summary>
    void Select(int index);
    void Next();
    Task<int> UploadAsync(IEnumerable<string> files);
}
