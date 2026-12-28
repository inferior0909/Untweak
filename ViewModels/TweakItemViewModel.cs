using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Tweaks.Gpu;

namespace Untweak.ViewModels
{
    /// <summary>One setting: its row in the list and its controls on the right.</summary>
    public sealed class TweakItemViewModel : ObservableObject
    {
        private readonly TweaksPageViewModel _page;
        private TweakDescriptor _tweak;
        private bool _customFpsOpen;
        private string? _customFpsText; // What was typed; null until then

        public List<TweakOptionViewModel> Options { get; private set; } = new List<TweakOptionViewModel>();
        public ICommand RestoreCommand { get; }

        public TweakItemViewModel(TweaksPageViewModel page, TweakDescriptor tweak)
        {
            _page = page;
            _tweak = tweak;
            Load(tweak);
            RestoreCommand = new AsyncRelayCommand(() => page.Main.RunWorkerAsync(
                new WorkerRequest { Action = "restore", TweakIds = { Id } }, "StatusRestoredOk", page));
        }

        /// <summary>Takes over newly read values. A typed frame rate is kept as an edit, but its box must not stay open after a restore.</summary>
        internal void Load(TweakDescriptor tweak)
        {
            _tweak = tweak;
            CloseCustomFps();
            var values = tweak.ControlKind switch
            {
                TweakControlKind.Slider => new List<string?>(),
                TweakControlKind.Toggle => new List<string?> { "true", "false" },
                TweakControlKind.FpsCap => tweak.Options.Select(o => (string?)o.Value).Append(null).ToList(),
                _ => tweak.Options.Select(o => (string?)o.Value).ToList()
            };
            if (!values.SequenceEqual(Options.Select(o => o.Value)))
                Options = values.Select(v => new TweakOptionViewModel(this, v)).ToList();
        }

        public override void Refresh()
        {
            foreach (var option in Options) option.Refresh();
            base.Refresh();
        }

        public string Id => _tweak.Id;
        public string GroupKey => _tweak.GroupKey;
        public string GroupTitle => Loc.Get(_tweak.GroupKey);
        public string Title => Loc.Get(_tweak.TitleKey);
        public HelpContent Help => DisplayText.FormatTweakHelp(_tweak);
        public string DisplayValue => DisplayText.FormatTweakListValue(_tweak);

        /// <summary>The line above the options: the displays differ, or why "Off" cannot be picked.</summary>
        public string? MixedNote
        {
            get
            {
                if (Id == GpuTweaks.IdAmdCleanup && !CanTurnOff && !IsLocked) return Loc.Get("AmdCleanupAlreadyOffNote");
                if (_tweak.CurrentValue != "mixed") return null;
                return _tweak.MixedDetail.Length > 0 ? Loc.Format("MixedOnNoteFmt", _tweak.MixedDetail.Split('/')) : Loc.Get("MixedNote");
            }
        }

        public string CurrentText => LabelOf(_tweak.CurrentValue);

        public bool IsDirty => _tweak.IsDirty;
        public bool IsHighlighted => _tweak.IsDirty || _tweak.DiffersFromRecommended;
        public bool IsLocked => _tweak.IsLocked;
        public bool IsEditable => !_tweak.IsLocked;
        public bool RequiresReboot => _tweak.RequiresReboot;
        public bool HasBackup => _tweak.HasBackup;
        public bool CanTurnOff => _tweak.CanTurnOff;

        public TweakControlKind ControlKind => _tweak.ControlKind;
        public bool HasTwoOptions => ControlKind == TweakControlKind.Toggle;

        internal string LabelOf(string value) => DisplayText.FormatTweakOptionLabel(_tweak, value);

        internal string? DisplaysOf(string? value) => ControlKind == TweakControlKind.FpsCap && value != null
            ? DisplayText.DisplaysForCap(_page.Main.Profile, value) : null;

        public string SelectedValue
        {
            get => _tweak.SelectedValue;
            internal set
            {
                if (_tweak.IsLocked || _page.Main.IsBusy) return;
                _tweak.SelectedValue = value;
                _page.OnEdited(this);
            }
        }

        // --- Slider

        public double NotchIndex
        {
            get => DisplayText.SpeedToNotchIndex(int.TryParse(SelectedValue, out int speed) ? speed : 10);
            set
            {
                if (value == NotchIndex) return;
                int idx = Math.Max(0, Math.Min(DisplayText.ClassicMouseSpeedNotches.Length - 1, (int)Math.Round(value) - 1));
                SelectedValue = DisplayText.ClassicMouseSpeedNotches[idx].ToString();
            }
        }

        // --- Options. A null value stands for the custom frame rate.

        internal bool IsOptionSelected(string? value) => value == null ? ShowCustomFps : !_customFpsOpen && Same(value, SelectedValue);

        internal bool IsOptionCurrent(string? value) =>
            IsDirty && (value == null ? IsCustomFps(_tweak.CurrentValue) : Same(value, _tweak.CurrentValue));

        internal bool IsOptionRecommended(string? value) => value != null && Same(value, _tweak.RecommendedValue);

        internal bool IsOptionEnabled(string? value) => value != "false" || _tweak.CanTurnOff;

        internal void SelectOption(string? value)
        {
            if (!IsOptionEnabled(value)) return;
            CloseCustomFps();
            _customFpsOpen = value == null;
            SelectedValue = value ?? (IsCustomFps(SelectedValue) ? SelectedValue : _tweak.CurrentValue);
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // --- Custom frame rate

        private bool IsCustomFps(string value) => ControlKind == TweakControlKind.FpsCap &&
            !string.IsNullOrEmpty(value) && _tweak.Options.All(o => !Same(o.Value, value));

        public bool ShowCustomFps => _customFpsOpen || IsCustomFps(SelectedValue);

        public string CustomFpsText
        {
            get => _customFpsText ?? (IsCustomFps(SelectedValue) ? SelectedValue : string.Empty);
            set
            {
                if (value == CustomFpsText) return;
                _customFpsText = value;
                _customFpsOpen = true;
                SelectedValue = ParseFps(value)?.ToString() ?? _tweak.CurrentValue; // Nothing out of range is ever applied
            }
        }

        public bool HasCustomFpsError => _customFpsText != null && ParseFps(_customFpsText) == null;

        public string CustomFpsUnit => (HasCustomFpsError ? $"{GpuTweaks.MinFpsCap}–{GpuTweaks.MaxFpsCap} " : "") + Loc.Get("LabelFpsUnit");

        private static int? ParseFps(string text) =>
            int.TryParse(text, out int fps) && fps >= GpuTweaks.MinFpsCap && fps <= GpuTweaks.MaxFpsCap ? fps : null;

        internal void CloseCustomFps()
        {
            _customFpsOpen = false;
            _customFpsText = null;
        }
    }

    public sealed class TweakOptionViewModel : ObservableObject
    {
        private readonly TweakItemViewModel _item;

        internal string? Value { get; }
        public ICommand SelectCommand { get; }

        public TweakOptionViewModel(TweakItemViewModel item, string? value)
        {
            _item = item;
            Value = value;
            SelectCommand = new RelayCommand(() => item.SelectOption(value));
        }

        public string Label => Value == null ? Loc.Get("OptCustom") : _item.LabelOf(Value);
        public string? Displays => _item.DisplaysOf(Value);
        public bool IsEnabled => _item.IsOptionEnabled(Value);
        public bool IsSelected => _item.IsOptionSelected(Value);
        public bool IsCurrent => _item.IsOptionCurrent(Value);
        public bool IsRecommended => _item.IsOptionRecommended(Value);

        /// <summary>The label plus what sighted users see beside it, from the color and in the tags. In the name, so that a change is announced.</summary>
        public string SpokenName => string.Join(", ", new[]
        {
            Label,
            Displays,
            IsSelected ? Loc.Get("SpokenSelected") : null,
            IsCurrent ? Loc.Get("LabelNow") : null,
            IsRecommended ? Loc.Get("SpokenRecommended") : null
        }.Where(part => part != null));
    }
}
