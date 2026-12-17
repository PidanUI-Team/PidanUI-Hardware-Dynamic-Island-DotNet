namespace DynamicIsland.Services.Interfaces;

public interface ISkipUacService
{
    bool IsAdministrator { get; }
    bool IsInstalled { get; }
    bool IsRunning { get; }
    bool IsEnabled { get; }
    string StatusMessage { get; }
    void SetEnabled(bool enabled);
    bool TryLaunchAndExit();
}
