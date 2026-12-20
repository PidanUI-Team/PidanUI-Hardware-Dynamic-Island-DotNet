using System.Windows;
using DynamicIsland.Models;
using DynamicIsland.Services.Interfaces;

namespace DynamicIsland.Services;

/// <summary>WPF 布局坐标已是 DIP，这里只复刻 Python 版 fit 的屏宽比例与边界。</summary>
public sealed class DpiScaleService : IScaleService
{
    public double Fit { get; private set; } = 1;

    public double ScreenWidth => SystemParameters.PrimaryScreenWidth;

    public double S(double value) => Math.Round(value * Fit, MidpointRounding.AwayFromZero);

    public void Refresh(double stripWidthDip, double userScale)
    {
        double width = ScreenWidth;
        if (width <= 0 || stripWidthDip <= 0)
        {
            Fit = 1;
            return;
        }

        if (userScale <= 0)
        {
            userScale = 1;
        }

        // 自适应基准先按原有口径（屏宽 45%，夹在 FitMin~FitMax）算，再乘用户倍率。
        // 上限只保留“不超屏宽 92%”：若仍套 FitMax=1.40，1.5x 在大屏上会被直接抹平。
        double baseFit = Math.Clamp(width * AppConstants.FitRatio / stripWidthDip, AppConstants.FitMin, AppConstants.FitMax);
        double fit = baseFit * userScale;
        fit = Math.Min(fit, width * AppConstants.FitMaxPercent / stripWidthDip);
        Fit = Math.Round(fit, 3);
    }
}
