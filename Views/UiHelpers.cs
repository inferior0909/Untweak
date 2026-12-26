using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.Views
{
    public sealed class HelpContent
    {
        public string HeaderLine { get; set; } = string.Empty;
        public bool IsHeaderBold { get; set; }
        public List<string> BodyLines { get; set; } = new List<string>();
    }

    public static class UiHelpers
    {
        public static readonly int[] ClassicMouseSpeedNotches = { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };

        private static Popup? _activePopup;
        private static Button? _activeHelpButton;
        private static bool _activePinned;
        private static DispatcherTimer? _hoverTimer;

        public static int SpeedToNotchIndex(int speed)
        {
            int bestIdx = 5;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < ClassicMouseSpeedNotches.Length; i++)
            {
                int d = Math.Abs(ClassicMouseSpeedNotches[i] - speed);
                if (d < bestDiff) { bestDiff = d; bestIdx = i; }
            }
            return bestIdx;
        }

        public static void OpenUri(string uri)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = uri, UseShellExecute = true };
                if (System.IO.File.Exists(uri))
                {
                    var dir = System.IO.Path.GetDirectoryName(uri);
                    if (!string.IsNullOrEmpty(dir))
                        psi.WorkingDirectory = dir;
                }
                Process.Start(psi);
            }
            catch { }
        }

        public static void CloseActiveHelpPopup()
        {
            _hoverTimer?.Stop();
            if (_activeHelpButton != null)
            {
                _activeHelpButton.Tag = null;
                _activeHelpButton = null;
            }
            if (_activePopup != null)
            {
                _activePopup.IsOpen = false;
                _activePopup = null;
            }
            _activePinned = false;
        }

        public static void HandleWindowPreviewMouseDown(DependencyObject? source)
        {
            if (_activePopup == null || !_activePopup.IsOpen) return;
            DependencyObject? cur = source;
            while (cur != null)
            {
                if (ReferenceEquals(cur, _activeHelpButton) || ReferenceEquals(cur, _activePopup.Child))
                    return;
                if (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                    cur = VisualTreeHelper.GetParent(cur);
                else
                    cur = LogicalTreeHelper.GetParent(cur);
            }
            CloseActiveHelpPopup();
        }

        public static bool IsHelpPopupOpen => _activePopup != null && _activePopup.IsOpen;

        public static string FormatTweakOptionLabel(TweakDescriptor t, string value)
        {
            if (t.ControlKind == TweakControlKind.Toggle)
            {
                if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    return Loc.Get("OptOn");
                if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                    return Loc.Get("OptOffShort");
                return string.Empty;
            }

            if (t.ControlKind == TweakControlKind.Slider)
            {
                if (int.TryParse(value, out int spd))
                {
                    int notch = SpeedToNotchIndex(spd) + 1;
                    return Loc.Format("LabelMouseNotchFmt", notch);
                }
                return string.Empty;
            }

            if (t.ControlKind == TweakControlKind.FpsCap)
            {
                if (string.IsNullOrEmpty(value)) return string.Empty;
                if (value == "0") return Loc.Get("OptOffShort");
                if (value == "custom") return Loc.Get("OptCustom");
                return $"{value} {Loc.Get("LabelFpsUnit")}";
            }

            if (string.IsNullOrEmpty(value)) return string.Empty;
            var opt = t.Options.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
            if (opt != null)
                return opt.LiteralLabel ?? Loc.Get(opt.LabelKey);

            return value;
        }

        public static string FormatTweakListValue(TweakDescriptor t)
        {
            if (t.IsLocked && string.IsNullOrEmpty(t.SelectedValue))
                return Loc.Get("TagLocked");
            return FormatTweakOptionLabel(t, t.SelectedValue);
        }

        public static HelpContent FormatTweakHelp(TweakDescriptor t)
        {
            var hc = new HelpContent { IsHeaderBold = true };
            string defPrefix = Loc.Get(t.Scope == TweakScope.Windows ? "HelpDefPrefixSys" : "HelpDefPrefixDrv");
            string recLabel = !string.IsNullOrEmpty(t.RecommendedValue)
                ? FormatTweakOptionLabel(t, t.RecommendedValue)
                : string.Empty;

            string defLabel = !string.IsNullOrEmpty(t.DefaultDisplayKey)
                ? Loc.Get(t.DefaultDisplayKey!)
                : (!string.IsNullOrEmpty(t.DefaultValue) ? FormatTweakOptionLabel(t, t.DefaultValue) : string.Empty);

            bool sameRecAndDef = !string.IsNullOrEmpty(recLabel) && !string.IsNullOrEmpty(defLabel)
                && string.Equals(t.RecommendedValue, t.DefaultValue, StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(recLabel))
            {
                if (string.IsNullOrEmpty(defLabel) || sameRecAndDef)
                    hc.HeaderLine = Loc.Format("HelpFmtRecOnly", recLabel);
                else
                    hc.HeaderLine = Loc.Format("HelpFmtRecAndDef", recLabel, defPrefix, defLabel);
            }
            else
            {
                if (string.IsNullOrEmpty(defLabel))
                    hc.HeaderLine = Loc.Get("HelpFmtPrefOnly");
                else
                    hc.HeaderLine = Loc.Format("HelpFmtPrefAndDef", defPrefix, defLabel);
            }

            string rawBody = Loc.Get(t.HelpKey);
            foreach (var line in SplitParagraphs(rawBody))
                hc.BodyLines.Add(line);

            if (t.IsLocked && !string.IsNullOrEmpty(t.LockReasonKey))
                hc.BodyLines.Add(Loc.Get(t.LockReasonKey!));

            return hc;
        }

        public static List<string> SplitParagraphs(string? raw)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            var parts = raw!.Replace("\r\n", "\n").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                var trimmed = p.Trim();
                if (trimmed.Length > 0) result.Add(trimmed);
            }
            return result;
        }

        /// <summary>Help text whose first line becomes the header (not bold) and the rest the body.</summary>
        public static HelpContent ParagraphHelp(string key)
        {
            var lines = SplitParagraphs(Loc.Get(key));
            return new HelpContent { HeaderLine = lines.FirstOrDefault() ?? string.Empty, BodyLines = lines.Skip(1).ToList() };
        }

        /// <summary>A line of text. A null <paramref name="color"/> or <paramref name="weight"/> is inherited from the parent.</summary>
        public static TextBlock MakeText(
            string text,
            double size,
            string? color = "ink",
            FontWeight? weight = null,
            double lineHeight = 0,
            bool wrap = false,
            bool ellipsis = false,
            Thickness margin = default,
            HorizontalAlignment h = HorizontalAlignment.Stretch,
            VerticalAlignment v = VerticalAlignment.Stretch)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = size,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = ellipsis ? TextTrimming.CharacterEllipsis : TextTrimming.None,
                Margin = margin,
                HorizontalAlignment = h,
                VerticalAlignment = v
            };
            if (color != null) tb.SetResourceReference(TextBlock.ForegroundProperty, color);
            if (weight.HasValue) tb.FontWeight = weight.Value;
            if (lineHeight > 0)
            {
                tb.LineHeight = lineHeight;
                tb.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            }
            return tb;
        }

        /// <summary>Sizes are written as in XAML and separated by spaces, e.g. "* 16 Auto".</summary>
        public static Grid MakeGrid(string columns, string rows = "", Thickness margin = default)
        {
            var converter = new GridLengthConverter();
            IEnumerable<GridLength> Sizes(string list) => list
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => (GridLength)converter.ConvertFromInvariantString(s));

            var grid = new Grid { Margin = margin };
            foreach (var size in Sizes(columns)) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = size });
            foreach (var size in Sizes(rows)) grid.RowDefinitions.Add(new RowDefinition { Height = size });
            return grid;
        }

        public static void Put(this Grid grid, UIElement child, int column = 0, int row = 0)
        {
            Grid.SetColumn(child, column);
            Grid.SetRow(child, row);
            grid.Children.Add(child);
        }

        public static Button BuildHelpTrigger(
            Func<HelpContent> contentProvider,
            bool onPageBg,
            double maxWidth = 404,
            Func<FrameworkElement?>? leftAlignTargetProvider = null)
        {
            var btn = new Button
            {
                Content = "?",
                Width = 32,
                Height = 32,
                VerticalAlignment = VerticalAlignment.Center
            };
            btn.SetResourceReference(FrameworkElement.StyleProperty, "HelpCircleButton");
            btn.SetResourceReference(Control.BackgroundProperty, onPageBg ? "hover" : "well");
            System.Windows.Automation.AutomationProperties.SetName(btn, Loc.IsZh ? "说明" : "Help");

            var popup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = true,
                Placement = PlacementMode.Custom,
                PopupAnimation = PopupAnimation.Fade
            };

            void RebuildAndOpen(bool pin)
            {
                if (_activePopup != null && _activePopup != popup)
                    CloseActiveHelpPopup();

                if (_activePopup == popup && popup.IsOpen)
                {
                    _activePinned = pin;
                    if (popup.Child is UIElement existingChild)
                        existingChild.IsHitTestVisible = pin;
                    return;
                }

                var hc = contentProvider();

                var bubBg = (Brush)Application.Current.FindResource("bub");

                double leftOffset = 0;
                double effectiveWidth = maxWidth;
                var alignTarget = leftAlignTargetProvider?.Invoke();
                if (alignTarget != null && alignTarget.IsLoaded && btn.IsLoaded)
                {
                    try
                    {
                        var pt = btn.TranslatePoint(new Point(btn.ActualWidth / 2.0, 0), alignTarget);
                        leftOffset = Math.Max(0, pt.X - 8);
                        if (alignTarget.ActualWidth > 120)
                            effectiveWidth = Math.Min(maxWidth, alignTarget.ActualWidth);
                    }
                    catch { leftOffset = 0; }
                }

                double maxTextWidth = Math.Max(120, effectiveWidth - 36);

                var stack = new StackPanel { MaxWidth = maxTextWidth };
                bool hasHeader = !string.IsNullOrWhiteSpace(hc.HeaderLine);
                if (hasHeader)
                {
                    stack.Children.Add(MakeText(hc.HeaderLine, 16, "BubTitleFg", hc.IsHeaderBold ? FontWeights.SemiBold : FontWeights.Normal,
                        lineHeight: 25.6, wrap: true));
                }

                for (int i = 0; i < hc.BodyLines.Count; i++)
                {
                    stack.Children.Add(MakeText(hc.BodyLines[i], 16, "BubBodyFg", FontWeights.Normal, lineHeight: 25.6, wrap: true,
                        margin: new Thickness(0, hasHeader || i > 0 ? 6 : 0, 0, 0)));
                }

                var bubble = new Border
                {
                    Background = bubBg,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(18, 14, 18, 15),
                    MaxWidth = effectiveWidth,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = stack,
                    Effect = new DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 36,
                        ShadowDepth = 14,
                        Direction = 270,
                        Opacity = 0.30
                    }
                };
                if (alignTarget != null)
                    bubble.Width = effectiveWidth;

                var arrow = new Polygon
                {
                    Points = new PointCollection { new Point(0, 8), new Point(8, 0), new Point(16, 8) },
                    Fill = bubBg,
                    Width = 16,
                    Height = 8,
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                const double ShadowPadX = 32;
                var container = MakeGrid("", "8 Auto", new Thickness(ShadowPadX, 4, ShadowPadX, 42));
                container.IsHitTestVisible = pin;
                container.SetResourceReference(TextElement.FontFamilyProperty, "AppFont");
                TextOptions.SetTextFormattingMode(container, TextFormattingMode.Display);
                TextOptions.SetTextRenderingMode(container, TextRenderingMode.ClearType);

                double arrowLeft = alignTarget != null
                    ? Math.Max(12, Math.Min(leftOffset, Math.Max(12, effectiveWidth - 28)))
                    : 10;
                arrow.Margin = new Thickness(arrowLeft, 0, 0, 0);
                container.Put(arrow);
                container.Put(bubble, row: 1);

                popup.Child = container;
                popup.PlacementTarget = alignTarget ?? (UIElement)btn;
                popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) =>
                {
                    double scaleX = (alignTarget != null && alignTarget.ActualWidth > 0)
                        ? targetSize.Width / alignTarget.ActualWidth
                        : 1.0;
                    double scaleY = (alignTarget != null && alignTarget.ActualHeight > 0)
                        ? targetSize.Height / alignTarget.ActualHeight
                        : 1.0;
                    double x = -ShadowPadX * scaleX;
                    double y = targetSize.Height;
                    if (alignTarget != null && alignTarget.IsLoaded && btn.IsLoaded)
                    {
                        try
                        {
                            var btnBottom = btn.TranslatePoint(new Point(0, btn.ActualHeight), alignTarget);
                            y = btnBottom.Y * scaleY;
                        }
                        catch { y = targetSize.Height; }
                    }
                    return new[] { new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Horizontal) };
                };

                btn.Tag = "open";
                _activePopup = popup;
                _activeHelpButton = btn;
                _activePinned = pin;
                popup.IsOpen = true;
            }

            popup.Closed += (_, __) =>
            {
                if (_activePopup == popup)
                {
                    btn.Tag = null;
                    _activePopup = null;
                    _activeHelpButton = null;
                    _activePinned = false;
                }
            };

            btn.MouseEnter += (_, __) =>
            {
                if (_activePopup == popup && popup.IsOpen) return;
                _hoverTimer?.Stop();
                _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
                _hoverTimer.Tick += (_, ___) =>
                {
                    _hoverTimer?.Stop();
                    if (btn.IsMouseOver)
                        RebuildAndOpen(pin: false);
                };
                _hoverTimer.Start();
            };

            btn.MouseLeave += (_, __) =>
            {
                _hoverTimer?.Stop();
                if (_activePopup == popup && !_activePinned)
                    CloseActiveHelpPopup();
            };

            btn.Click += (_, e) =>
            {
                e.Handled = true;
                _hoverTimer?.Stop();
                if (_activePopup == popup && popup.IsOpen && _activePinned)
                {
                    CloseActiveHelpPopup();
                }
                else
                {
                    RebuildAndOpen(pin: true);
                }
            };

            btn.GotKeyboardFocus += (_, __) =>
            {
                if (_activePopup != popup || !popup.IsOpen)
                    RebuildAndOpen(pin: false);
            };

            btn.LostKeyboardFocus += (_, __) =>
            {
                if (_activePopup == popup && !_activePinned)
                    CloseActiveHelpPopup();
            };

            btn.Unloaded += (_, __) =>
            {
                if (_activeHelpButton == btn)
                    CloseActiveHelpPopup();
            };

            return btn;
        }

        public static UIElement BuildPartArtwork(string partKey, bool isSelected)
        {
            string a1Key = isSelected ? "PartArtInv1" : "PartArt1";
            string a2Key = isSelected ? "PartArtInv2" : "PartArt2";
            string a3Key = isSelected ? "PartArtInv3" : "PartArt3";
            string bgKey = isSelected ? "inv" : "sheet";

            Brush a1 = (Brush)Application.Current.FindResource(a1Key);
            Brush a2 = (Brush)Application.Current.FindResource(a2Key);
            Brush a3 = (Brush)Application.Current.FindResource(a3Key);
            Brush cardBg = (Brush)Application.Current.FindResource(bgKey);

            var canvas = new Canvas
            {
                Width = (partKey == "gpu" || partKey == "monitor" || partKey == "disk") ? 379 : 185,
                Height = 168,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom
            };

            void AddRect(double x, double y, double w, double h, double r, Brush fill)
            {
                var rect = new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                canvas.Children.Add(rect);
            }

            void AddPath(string data, Brush? fill, Brush? stroke = null, double strokeThickness = 0)
            {
                var path = new Path
                {
                    Data = Geometry.Parse(data),
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = strokeThickness
                };
                canvas.Children.Add(path);
            }

            switch (partKey)
            {
                case "gpu":
                {
                    AddRect(150, 34, 8, 124, 2, a3);
                    AddRect(158, 46, 260, 102, 12, a2);
                    AddRect(196, 148, 120, 10, 2, a3);
                    var bladeGeom = Geometry.Parse("M-5 -8C-13 -16 -15 -27 -9 -34C0 -37 9 -36 15 -32C6 -28 3 -19 5 -8z");
                    double[] angles = { 0, 51.4, 102.9, 154.3, 205.7, 257.1, 308.6 };
                    foreach (double cx in new[] { 214.0, 318.0 })
                    {
                        var g = new Canvas();
                        var tg = new TransformGroup();
                        tg.Children.Add(new ScaleTransform(1.02, 1.02));
                        tg.Children.Add(new TranslateTransform(cx, 97));
                        g.RenderTransform = tg;

                        var outer = new Ellipse { Width = 80, Height = 80, Fill = a1 };
                        Canvas.SetLeft(outer, -40);
                        Canvas.SetTop(outer, -40);
                        g.Children.Add(outer);

                        foreach (var ang in angles)
                        {
                            g.Children.Add(new Path
                            {
                                Data = bladeGeom,
                                Fill = a3,
                                RenderTransform = new RotateTransform(ang)
                            });
                        }

                        var hub = new Ellipse { Width = 18, Height = 18, Fill = a3 };
                        Canvas.SetLeft(hub, -9);
                        Canvas.SetTop(hub, -9);
                        g.Children.Add(hub);
                        canvas.Children.Add(g);
                    }
                    break;
                }

                case "cpu":
                    for (int i = 0; i < 4; i++)
                    {
                        int p = i * 18;
                        AddRect(118 + p, 86, 8, 14, 2, a3);
                        AddRect(94, 110 + p, 14, 8, 2, a3);
                    }
                    AddRect(104, 96, 110, 110, 10, a2);
                    AddRect(122, 114, 90, 90, 6, a1);
                    break;

                case "ram":
                    foreach (double x in new[] { 108.0, 144.0 })
                    {
                        AddRect(x, 50, 26, 140, 4, a2);
                        for (int y = 62; y <= 126; y += 32)
                            AddRect(x + 6, y, 14, 24, 2, a3);
                    }
                    break;

                case "monitor":
                    AddRect(176, 40, 260, 150, 12, a2);
                    AddRect(186, 50, 240, 140, 5, a1);
                    AddPath("M250 170L330 50h34L284 170z", a2);
                    AddPath("M300 170L380 50h10L310 170z", a2);
                    break;

                case "disk":
                    AddRect(150, 90, 260, 52, 6, a2);
                    AddRect(168, 102, 56, 28, 3, a3);
                    AddRect(236, 102, 56, 28, 3, a3);
                    AddRect(304, 102, 34, 28, 3, a1);
                    AddPath("M150 108a8 8 0 0 1 0 16z", cardBg);
                    break;

                case "net":
                    AddRect(92, 76, 116, 116, 12, a2);
                    AddPath("M108 176v-52h14v-12h14v-12h40v80z", a1);
                    for (int x = 126; x <= 162; x += 12)
                        AddPath($"M{x} 150v26", null, a3, 5);
                    break;
            }

            return canvas;
        }

        private static UIElement MakeStrokeIcon(double width, double height, string data, Brush stroke, double thickness)
        {
            var inner = new Canvas { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(new Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            });
            return inner;
        }

        public static UIElement BuildCheckmarkIcon(Brush stroke, double thickness = 2.4) =>
            MakeStrokeIcon(16, 16, "M3 8.5 L6.5 12 L13 4.5", stroke, thickness);

        public static UIElement BuildArrowIcon(bool right, Brush stroke) =>
            MakeStrokeIcon(16, 16, right ? "M6 3 L11 8 L6 13" : "M10 3 L5 8 L10 13", stroke, 1.8);

        public static UIElement BuildRightArrowLine(Brush stroke) =>
            MakeStrokeIcon(18, 12, "M1 6 H16 M11.5 1.5 L16 6 L11.5 10.5", stroke, 1.8);

        public static Border MakePillTag(string text, string bgKey, string fgKey)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 2, 10, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            b.SetResourceReference(Border.BackgroundProperty, bgKey);
            b.Child = MakeText(text, 15, fgKey, FontWeights.SemiBold);
            return b;
        }

        public static bool ShowConfirmDialog(Window? owner, string title, string body, string confirmText, string cancelText)
        {
            bool accepted = false;
            ShowModalDialog(owner, title, 440, 220, MakeDialogBodyText(body), (dlg, buttons) =>
            {
                var cancelBtn = new Button { Content = cancelText, Height = 44, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
                cancelBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryOnCardButton");
                cancelBtn.Click += (_, __) => dlg.Close();

                var okBtn = new Button { Content = confirmText, Height = 44, MinWidth = 104 };
                okBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                okBtn.Click += (_, __) => { accepted = true; dlg.Close(); };

                buttons.Children.Add(cancelBtn);
                buttons.Children.Add(okBtn);
            });
            return accepted;
        }

        public static void ShowErrorDialog(Window? owner, string title, string message)
        {
            ShowModalDialog(owner, title, 460, 220, MakeDialogBodyText(message), (dlg, buttons) =>
            {
                var okBtn = new Button { Content = Loc.Get("BtnOk"), Height = 44, MinWidth = 100 };
                okBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                okBtn.Click += (_, __) => dlg.Close();
                buttons.Children.Add(okBtn);
            });
        }

        public static void ShowOperationLogDialog(Window? owner, IReadOnlyList<TweakOperationLog> logs)
        {
            string body = logs.Count == 0
                ? Loc.Get("NoLogYet")
                : string.Join(Environment.NewLine, logs.Select(l => $"[{(l.Success ? "OK" : "ERR")}] {l.TweakId}: {l.Message}"));

            var tb = new TextBox
            {
                Text = body,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 14,
                Padding = new Thickness(14, 12, 14, 12),
                BorderThickness = new Thickness(0)
            };
            tb.SetResourceReference(Control.BackgroundProperty, "well");
            tb.SetResourceReference(Control.ForegroundProperty, "ink");
            var logHost = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = tb };
            logHost.SetResourceReference(Border.BackgroundProperty, "well");

            ShowModalDialog(owner, Loc.Get("LogDialogTitle"), 560, 360, logHost, (dlg, buttons) =>
            {
                var closeBtn = new Button { Content = Loc.Get("BtnOk"), Height = 44, MinWidth = 100 };
                closeBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
                closeBtn.Click += (_, __) => dlg.Close();
                buttons.Children.Add(closeBtn);
            }, canResize: true, margin: new Thickness(24, 20, 24, 20));
        }

        private static TextBlock MakeDialogBodyText(string text)
        {
            var tb = MakeText(text, 15, "mute", wrap: true);
            tb.LineHeight = 22;
            return tb;
        }

        private static void ShowModalDialog(
            Window? owner,
            string title,
            double width,
            double height,
            UIElement body,
            Action<Window, StackPanel> buildButtons,
            bool canResize = false,
            Thickness? margin = null)
        {
            var dlg = CreateBaseDialog(owner, title, width, height, canResize);
            if (!canResize)
            {
                dlg.MinHeight = height;
                dlg.SizeToContent = SizeToContent.Height; // A fixed height cuts off longer text
            }
            var root = MakeGrid("", "Auto * Auto", margin ?? new Thickness(26, 22, 26, 24));
            root.Put(MakeText(title, 22, "ink", FontWeights.Bold, margin: new Thickness(0, 0, 0, canResize ? 14 : 12)));

            root.Put(body, row: 1);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, canResize ? 16 : 20, 0, 0)
            };
            buildButtons(dlg, buttons);
            root.Put(buttons, row: 2);

            dlg.Content = WrapDialogCard(root);
            dlg.ShowDialog();
        }

        private static Window CreateBaseDialog(Window? owner, string title, double width, double height, bool canResize = false)
        {
            var dlg = new Window
            {
                Owner = owner,
                Title = title,
                Width = width,
                Height = height,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = canResize ? ResizeMode.CanResize : ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false
            };
            dlg.SetResourceReference(Control.FontFamilyProperty, "AppFont");
            dlg.PreviewKeyDown += (_, ke) => { if (ke.Key == Key.Escape) { dlg.Close(); ke.Handled = true; } };
            return dlg;
        }

        private static Border WrapDialogCard(UIElement child)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(18),
                Margin = new Thickness(16),
                Child = child,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 28,
                    ShadowDepth = 10,
                    Direction = 270,
                    Opacity = 0.28
                }
            };
            card.SetResourceReference(Border.BackgroundProperty, "sheet");
            return card;
        }
    }
}
