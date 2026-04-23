using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Rapstar_WinUI
{
    public class AppState
    {
        public static List<string> CurrentLyrics { get; set; } = new();
        public static string? CurrentBeatPath { get; set; }

        public static string KeywordsText { get; set; } = "";
        public static int LengthSelectedIndex { get; set; } = 1; // default Medium
        public static int TempoSelectedIndex { get; set; } = 3;  // default Energetic/90
        public static string LyricsBoxText { get; set; } = "";
    }

}
