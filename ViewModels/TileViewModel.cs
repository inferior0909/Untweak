using System;
using System.Windows.Input;

namespace Untweak.ViewModels
{
    /// <summary>A clickable card or row that can be the selected one: to-dos, hardware, the status list and the test steps.</summary>
    public sealed class TileViewModel : ObservableObject
    {
        private string _title = string.Empty;
        private string _value = string.Empty;
        private string _secondLine = string.Empty;
        private string _note = string.Empty;
        private bool _isSelected;
        private bool _isDone;

        public string Key { get; }
        public int Number { get; }
        public ICommand SelectCommand { get; }

        public TileViewModel(string key, int number, Action select)
        {
            Key = key;
            Number = number;
            SelectCommand = new RelayCommand(select);
        }

        public string Title { get => _title; set => SetProperty(ref _title, value); }
        public string Value { get => _value; set { if (SetProperty(ref _value, value)) OnPropertyChanged(nameof(SpokenValue)); } }
        public string SecondLine { get => _secondLine; set => SetProperty(ref _secondLine, value); }
        public string Note { get => _note; set { if (SetProperty(ref _note, value)) OnPropertyChanged(nameof(SpokenValue)); } }
        public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
        public bool IsDone { get => _isDone; set => SetProperty(ref _isDone, value); }
        public string SpokenValue => Note.Length == 0 ? Value : $"{Value}, {Note}";
    }
}
