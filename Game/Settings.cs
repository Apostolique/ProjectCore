using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace GameProject {
    public class Settings {
        public float MusicVolume { get; set; } = 0.32f;
        public float SfxVolume { get; set; } = 0.8f;

        /// <summary>
        /// The relay that pairs two players and forwards their lines, deployed from <c>Server/</c>.
        /// </summary>
        /// <remarks>
        /// Desktop reads this out of <c>Settings.json</c> next to the executable, so it can be
        /// pointed somewhere else without a rebuild. The browser has nowhere to keep a file, so it
        /// uses whatever is compiled in here. To test against a relay running locally, use
        /// <c>ws://127.0.0.1:8090/ws</c> and not <c>localhost</c>: the name resolves to IPv6 first
        /// and wrangler only listens on IPv4, which costs about two seconds per connect.
        /// </remarks>
        public string RelayUrl { get; set; } = "wss://projectcore-relay.apostolique.workers.dev/ws";
    }

    public class Run {
        public int Wave { get; set; }
        public int Score { get; set; }
        public int Kills { get; set; }
        public string Date { get; set; } = "";
    }

    public class Scores {
        public List<Run> Best { get; set; } = [];

        public bool Add(Run run, int keep = 10) {
            Best.Add(run);
            Best.Sort((a, b) => b.Score.CompareTo(a.Score));
            bool made = Best.IndexOf(run) < keep;
            if (Best.Count > keep) Best.RemoveRange(keep, Best.Count - keep);
            return made;
        }

        public Run? Top => Best.Count > 0 ? Best[0] : null;
    }

    /// <summary>
    /// Reads and writes the json files next to the executable. The browser has no writable
    /// directory, so a host there installs <see cref="Read"/> and <see cref="Write"/> and the
    /// same files go somewhere else under the same names. A file the host declines to keep loads
    /// its defaults every time.
    /// </summary>
    public static class Store {
        public const string SettingsFile = "Settings.json";
        public const string ScoresFile = "Scores.json";

        /// <summary>Returns the stored text for a file, or null if the host has nowhere to keep
        /// that one. Left null on desktop, where the file system answers instead.</summary>
        public static Func<string, string?>? Read;
        public static Action<string, string>? Write;

        public static T Load<T>(string name, JsonTypeInfo<T> info) where T : new() {
            try {
                string? text = ReadText(name);
                if (text != null) return JsonSerializer.Deserialize(text, info) ?? new T();

                T fresh = new T();
                Save(name, fresh, info);
                return fresh;
            } catch (Exception e) {
                Console.WriteLine($"could not read {name}: {e.Message}");
                return new T();
            }
        }

        public static void Save<T>(string name, T value, JsonTypeInfo<T> info) {
            try {
                WriteText(name, JsonSerializer.Serialize(value, info));
            } catch (Exception e) {
                Console.WriteLine($"could not write {name}: {e.Message}");
            }
        }

        static string? ReadText(string name) {
            if (Read != null) return Read(name);
#if BLAZORGL
            return null;
#else
            string path = Path(name);
            return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;
#endif
        }

        static void WriteText(string name, string text) {
            if (Write != null) {
                Write(name, text);
                return;
            }
#if !BLAZORGL
            System.IO.File.WriteAllText(Path(name), text);
#endif
        }

#if !BLAZORGL
        static string Path(string name) =>
            System.IO.Path.Combine(AppContext.BaseDirectory, name);
#endif
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
    [JsonSerializable(typeof(Settings))]
    [JsonSerializable(typeof(Scores))]
    internal partial class JsonContext : JsonSerializerContext { }
}
