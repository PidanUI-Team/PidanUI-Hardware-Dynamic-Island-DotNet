namespace DynamicIsland.Services.Interfaces;

/// <summary>按屏宽 45% 计算的 DIP 缩放，等价于 Python 版 S() 去掉 dpi 因子后的部分。</summary>
public interface IScaleService
{
    double Fit { get; }
    double ScreenWidth { get; }
    double S(double value);
    void Refresh(double stripWidthDip);
}
