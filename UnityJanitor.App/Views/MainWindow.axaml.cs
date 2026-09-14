using Avalonia.Controls;
using UnityJanitor.App.Services;
using UnityJanitor.App.ViewModels;

namespace UnityJanitor.App.Views;

public partial class MainWindow : Window {
    public MainWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e) {
        base.OnClosed(e);
        if (DataContext is MainWindowViewModel main)
            SettingsStore.Save(main.CollectSettings());
    }
}
