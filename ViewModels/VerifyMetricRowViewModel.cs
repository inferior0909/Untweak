using System;
using System.Globalization;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.ViewModels
{
    /// <summary>One row of the result table: both values, their bars and the change.</summary>
    public sealed class VerifyMetricRowViewModel
    {
        private readonly VerifyMetricDiff _diff;
        private readonly bool _isFps;

        public string Label { get; }

        public VerifyMetricRowViewModel(string labelKey, VerifyMetricDiff diff, bool isFps)
        {
            Label = Loc.Get(labelKey);
            _diff = diff;
            _isFps = isFps;
        }

        public string BeforeText => Format(_diff.Before);
        public string AfterText => Format(_diff.After);

        /// <summary>Bar length, 0 to 1. The larger value fills the row.</summary>
        public double BeforeRatio => Ratio(_diff.Before);
        public double AfterRatio => Ratio(_diff.After);

        public bool IsChanged => _diff.Available && !_diff.IsNoChange;
        public bool IsNeutral => _diff.IsNeutral; // Neither direction is better, so the change is not emphasized
        public bool IsWorse => IsChanged && !IsNeutral && _diff.IsWorse;

        public string ChangeText
        {
            get
            {
                if (!_diff.Available) return "—";
                if (!IsChanged) return Loc.Get("VerifyDeltaSame");
                string direction = _diff.DeltaPercentRounded > 0 ? "Up" : "Down";
                return Loc.Format($"VerifyDelta{direction}{(_diff.HigherIsBetter ? "Fps" : "Ms")}", Math.Abs(_diff.DeltaPercentRounded));
            }
        }

        private double Ratio(double value)
        {
            double max = Math.Max(_diff.Before, _diff.After);
            return _diff.Available && max > 0 ? Math.Max(0, value / max) : 0;
        }

        private string Format(double value) =>
            !_diff.Available ? "—"
            : _isFps ? Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
            : Loc.Format("VerifyMsUnit", value.ToString("0.0", CultureInfo.InvariantCulture));
    }
}
