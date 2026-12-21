namespace DynamicIsland.Services.Interfaces;

/// <summary>按屏宽 45% 计算的 DIP 缩放，等价于 Python 版 S() 去掉 dpi 因子后的部分。</summary>
public interface IScaleService
{
    double Fit { get; }
    double ScreenWidth { get; }
    double S(double value);

    /// <summary>
    /// 重算缩放：先按屏宽 45% 得出自适应基准，再乘用户在「灵动岛大小」里选的倍率，
    /// 最后只受“不超过屏宽 92%”约束，避免倍率被自适应上限吃掉。
    /// </summary>
    void Refresh(double stripWidthDip, double userScale);
}
