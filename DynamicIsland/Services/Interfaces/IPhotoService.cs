using System.Windows.Media;

namespace DynamicIsland.Services.Interfaces;

/// <summary>轮换图冻结原因：不同原因互不覆盖，全部解除后才会恢复自动轮换。</summary>
public enum PhotoFreezeReason
{
    /// <summary>灵动岛收起为托盘隐藏：停止轮换与后台解码。</summary>
    Hidden,
    /// <summary>设置中禁用自动轮换：只停止定时推进，当前图与手动切换保持可用。</summary>
    AutoRotation,
}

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
    /// <summary>
    /// 冻结轮换：按原因记录冻结状态，同一时间可叠加多个原因，全部解除后才会恢复自动轮换。
    /// 隐藏原因会连同后台解码一起暂停；禁用自动轮换原因只停止定时推进，当前图与手动切换仍可用。
    /// </summary>
    void Freeze(PhotoFreezeReason reason);
    /// <summary>解除指定原因的冻结：全部解除后按当前启用状态恢复自动轮换，并补解冻期间错过的解码。</summary>
    void Resume(PhotoFreezeReason reason);
    /// <summary>按目录序号直接切换到指定轮换图。</summary>
    void Select(int index);
    void Next();
    Task<int> UploadAsync(IEnumerable<string> files);
}
