using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Untweak.ViewModels
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        /// <summary>Re-reads every bound property. Controls, focus and scroll position stay as they are.</summary>
        public virtual void Refresh() => OnPropertyChanged(string.Empty);

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }
    }
}
