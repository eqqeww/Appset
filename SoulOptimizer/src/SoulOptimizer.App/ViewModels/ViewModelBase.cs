using CommunityToolkit.Mvvm.ComponentModel;

namespace SoulOptimizer.App.ViewModels;

public enum AppPageKey
{
    Dashboard,
    Optimization,
    NetworkQos,
    Benchmark,
    BackupRollback,
    Settings
}

public abstract class ViewModelBase : ObservableObject
{
    public virtual Task OnNavigatedToAsync() => Task.CompletedTask;
}
