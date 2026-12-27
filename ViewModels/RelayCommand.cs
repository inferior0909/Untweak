using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Untweak.ViewModels
{
    public sealed class RelayCommand : ICommand
    {
        private readonly Action _execute;

        public RelayCommand(Action execute) => _execute = execute;

        event EventHandler? ICommand.CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _execute();
    }

    /// <summary>Unavailable while it runs, so a second click cannot start it again.</summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        private readonly Func<Task> _execute;
        private bool _running;

        public AsyncRelayCommand(Func<Task> execute) => _execute = execute;

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => !_running;

        public async void Execute(object? parameter)
        {
            if (_running) return;
            SetRunning(true);
            try { await _execute(); }
            finally { SetRunning(false); }
        }

        private void SetRunning(bool running)
        {
            _running = running;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
