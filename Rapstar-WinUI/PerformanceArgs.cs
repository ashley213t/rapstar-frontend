using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Rapstar_WinUI
{
    public class PerformanceArgs
    {
        public List<string> Lines { get; init; } = new();
        public int Bpm { get; init; }
        public string WavPath { get; init; } = "";
    }
}
