using System.Collections.Generic;
using Untweak.Models;

namespace Untweak.Services
{
    /// <summary>Everything a view model shows outside its own page. The self-check replaces it, so no window opens.</summary>
    public interface IDialogService
    {
        bool Confirm(string title, string body, string confirmText);

        /// <summary>Lists what restoring the initial settings would change, by the names used on the pages.</summary>
        /// <param name="discardsEdits">Whether there are unapplied edits, which are lost too.</param>
        bool ConfirmRestoreAll(IReadOnlyList<string> toolChanged, IReadOnlyList<string> changedElsewhere,
            IReadOnlyList<TweakOperationLog> unreadable, bool discardsEdits);

        void ShowError(string title, string message);

        /// <param name="canUndoRest">Whether the log is of an apply that changed something, which can still be undone.</param>
        void ShowLog(IReadOnlyList<TweakOperationLog> logs, bool canUndoRest);
        void ShowAbout();
        void OpenUri(string uri);
    }
}
