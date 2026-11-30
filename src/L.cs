using System;
using System.Globalization;

namespace Dove
{
    /// <summary>App-wide constants and display scaling.</summary>
    public static class L
    {
        public const string Version = "0.1.0";
        /// <summary>Display scale (1 = 96 DPI). Fixed sizes go through S() so they do not shrink at 125%/150%.</summary>
        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }
    }
}
