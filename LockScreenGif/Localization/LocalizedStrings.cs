using System.ComponentModel;
using Microsoft.UI.Xaml.Data;

namespace LockscreenGif.Localization;

// One application resource shared by all bindings, including off-screen pages in the navigation cache.
public sealed class LocalizedStrings : INotifyPropertyChanged, IValueConverter
{
    public int Revision { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalizedStrings()
    {
        Loc.Changed += (_, _) =>
        {
            Revision++;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Revision)));
        };
    }

    public object Convert(object value, Type targetType, object parameter, string language) => Loc.Get((string)parameter);

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
