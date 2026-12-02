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

    public void Refresh(double stripWidthDip)
    {
        double width = ScreenWidth;
        if (width <= 0 || stripWidthDip <= 0)
        {
            Fit = 1;
            return;
        }

        double fit = width * AppConstants.FitRatio / stripWidthDip;
        fit = Math.Clamp(fit, AppConstants.FitMin, AppConstants.FitMax);
        fit = Math.Min(fit, width * AppConstants.FitMaxPercent / stripWidthDip);
        Fit = Math.Round(fit, 3);
    }
}
