namespace UnityJanitor.App.ViewModels.Pages;

public class PlaceholderPageViewModel : ViewModelBase {
    public string Title { get; }
    public string Note { get; }

    public PlaceholderPageViewModel(string title, string note) {
        Title = title;
        Note = note;
    }
}
