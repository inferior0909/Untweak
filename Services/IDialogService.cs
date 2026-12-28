using System.Collections.Generic;
using Untweak.Models;

namespace Untweak.Services
{
    /// <summary>Everything a view model shows outside its own page. The self-check replaces it, so no window opens.</summary>
    public interface IDialogService
    {
        bool Confirm(string title, string body, string confirmText);
        void ShowError(string title, string message);
        void ShowLog(IReadOnlyList<TweakOperationLog> logs);
        void ShowAbout();
        void OpenUri(string uri);
    }
}
