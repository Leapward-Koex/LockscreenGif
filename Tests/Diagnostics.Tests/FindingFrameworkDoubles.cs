// Only the framework plumbing is substituted. Tests exercise the production finding view model.
namespace CommunityToolkit.Mvvm.ComponentModel
{
    public abstract class ObservableObject : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new(name));

        protected bool SetProperty<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }

            field = value;
            OnPropertyChanged(name);
            return true;
        }
    }
}

namespace Microsoft.UI.Xaml
{
    public enum Visibility
    {
        Visible,
        Collapsed,
    }
}
