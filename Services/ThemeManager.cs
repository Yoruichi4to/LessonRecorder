using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Светлая и тёмная темы (как в LessonForm): все цвета интерфейса —
    /// ресурсы приложения, тема подменяет их целиком.
    /// </summary>
    public static class ThemeManager
    {
        public const string Light = "Light";
        public const string Dark = "Dark";

        public static string Current { get; private set; } = Dark;

        private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static readonly Dictionary<string, string> DarkColors = new Dictionary<string, string>
        {
            ["BackgroundBrush"] = "#0F1113",
            ["PanelBrush"] = "#171A1E",
            ["PanelHoverBrush"] = "#1E2227",
            ["InputBrush"] = "#111316",
            ["BorderBrush"] = "#2A2F35",
            ["TextBrush"] = "#F2F4F7",
            ["SecondaryTextBrush"] = "#8E96A1",
            ["AccentBrush"] = "#4D8DFF",
            ["AccentDarkBrush"] = "#1A2C4D",
            ["GreenBrush"] = "#2FC66D",
            ["GreenDarkBrush"] = "#163826",
            ["RedBrush"] = "#FF5D5D",
            ["RedDarkBrush"] = "#3A1A1C",
            ["OrangeBrush"] = "#FFB547",
            ["OrangeDarkBrush"] = "#3A2C14",
            ["PurpleBrush"] = "#B18CFF",
            ["PurpleDarkBrush"] = "#2A2140",
            ["ControlBrush"] = "#22272D",
            ["ControlBorderBrush"] = "#323840",
            ["ControlHoverBorderBrush"] = "#4A525C",
            ["CheckBoxBorderBrush"] = "#5A626C",
            ["ScrollThumbBrush"] = "#3A4149",
            ["ScrollThumbHoverBrush"] = "#56606B",
            ["ScrollTrackHoverBrush"] = "#14FFFFFF",
            ["DangerBorderBrush"] = "#5A2A2D",
            ["WarnBorderBrush"] = "#5C4720",
            ["SuccessBorderBrush"] = "#275C3D",
            ["HintTextBrush"] = "#5B626C",
            ["CommentTextBrush"] = "#C9CED6",
            ["SubtleBrush"] = "#121418",
            ["OverdueCardBrush"] = "#1E1517",
            ["OverdueBorderBrush"] = "#6A2A2E",
            ["BookedBorderBrush"] = "#244A34",
            ["ToastBrush"] = "#F2222831",
            ["ToastBorderBrush"] = "#3A4350",
            ["PopupBrush"] = "#1B1F24",
            ["PopupItemBrush"] = "#22272E",
            ["OnAccentBrush"] = "#FFFFFF"
        };

        /// <summary>Светлая палитра в духе LessonForm (#F5F5F7 фон, белые карточки, синий акцент).</summary>
        private static readonly Dictionary<string, string> LightColors = new Dictionary<string, string>
        {
            ["BackgroundBrush"] = "#F5F5F7",
            ["PanelBrush"] = "#FFFFFF",
            ["PanelHoverBrush"] = "#F0F1F5",
            ["InputBrush"] = "#FFFFFF",
            ["BorderBrush"] = "#E3E3E7",
            ["TextBrush"] = "#1A1A1E",
            ["SecondaryTextBrush"] = "#74747C",
            ["AccentBrush"] = "#4C6FFF",
            ["AccentDarkBrush"] = "#E9EEFF",
            ["GreenBrush"] = "#1F9E66",
            ["GreenDarkBrush"] = "#E4F7EE",
            ["RedBrush"] = "#E0454B",
            ["RedDarkBrush"] = "#FDECEC",
            ["OrangeBrush"] = "#C9671A",
            ["OrangeDarkBrush"] = "#FCEEDF",
            ["PurpleBrush"] = "#7B52E0",
            ["PurpleDarkBrush"] = "#F0EAFD",
            ["ControlBrush"] = "#F2F3F6",
            ["ControlBorderBrush"] = "#DDDEE4",
            ["ControlHoverBorderBrush"] = "#B9BCC7",
            ["CheckBoxBorderBrush"] = "#A3A6B0",
            ["ScrollThumbBrush"] = "#CDCFD6",
            ["ScrollThumbHoverBrush"] = "#A6A9B3",
            ["ScrollTrackHoverBrush"] = "#0C000000",
            ["DangerBorderBrush"] = "#F4C5C7",
            ["WarnBorderBrush"] = "#F1D3B4",
            ["SuccessBorderBrush"] = "#BDE6D2",
            ["HintTextBrush"] = "#A3A6AE",
            ["CommentTextBrush"] = "#3B3E46",
            ["SubtleBrush"] = "#F6F7F9",
            ["OverdueCardBrush"] = "#FFF6F6",
            ["OverdueBorderBrush"] = "#F2B9BC",
            ["BookedBorderBrush"] = "#BDE6D2",
            ["ToastBrush"] = "#F2FFFFFF",
            ["ToastBorderBrush"] = "#DDDEE4",
            ["PopupBrush"] = "#FFFFFF",
            ["PopupItemBrush"] = "#F4F5F8",
            ["OnAccentBrush"] = "#FFFFFF"
        };

        public static void Apply(string theme)
        {
            if (Application.Current == null)
            {
                return;
            }

            Current = theme == Light ? Light : Dark;
            Dictionary<string, string> colors = Current == Light ? LightColors : DarkColors;

            foreach (KeyValuePair<string, string> pair in colors)
            {
                var brush = new SolidColorBrush(C(pair.Value));
                brush.Freeze();
                Application.Current.Resources[pair.Key] = brush;
            }
        }
    }
}
