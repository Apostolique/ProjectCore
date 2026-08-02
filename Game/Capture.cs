using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameProject {
    /// <summary>
    /// Saves the back buffer to a png. `F12` writes one next to the executable, and setting
    /// `PROJECTCORE_SHOTS` to a comma separated list of seconds writes one at each of those and
    /// then exits, which is how the game gets looked at without a person driving it.
    /// </summary>
    public static class Capture {
        public static bool Scheduled => _schedule.Count > 0;

        public static void ReadSchedule() {
#if !BLAZORGL
            string? spec = Environment.GetEnvironmentVariable("PROJECTCORE_SHOTS");
            if (string.IsNullOrWhiteSpace(spec)) return;

            foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries)) {
                if (float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float at)) {
                    _schedule.Add(at);
                }
            }
            _schedule.Sort();
#endif
        }

        /// <summary>Returns the file to write this frame, or null. Call once per Draw.</summary>
        public static string? Due(float elapsed) {
            if (_schedule.Count == 0 || elapsed < _schedule[0]) return null;
            float at = _schedule[0];
            _schedule.RemoveAt(0);
            return $"shot-{at.ToString("0.0", CultureInfo.InvariantCulture)}s.png";
        }

        public static void Save(GraphicsDevice gd, string path) {
#if !BLAZORGL
            try {
                int w = gd.PresentationParameters.BackBufferWidth;
                int h = gd.PresentationParameters.BackBufferHeight;
                if (w <= 0 || h <= 0) return;

                Color[] data = new Color[w * h];
                gd.GetBackBufferData(data);

                using Texture2D tex = new Texture2D(gd, w, h);
                tex.SetData(data);
                using System.IO.Stream fs = System.IO.File.Create(path);
                tex.SaveAsPng(fs, w, h);
            } catch (Exception e) {
                Console.WriteLine("capture failed: " + e.Message);
            }
#endif
        }

        static readonly List<float> _schedule = [];
    }
}
