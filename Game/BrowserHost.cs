#if BROWSER
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace GameProject {
    /// <summary>
    /// What the game asks of the page it runs in. Every function here is defined by the script
    /// in `index.html`.
    /// </summary>
    [SupportedOSPlatform("browser")]
    public static partial class BrowserHost {
        /// <summary>Device pixels the browser packs into a CSS pixel.</summary>
        [JSImport("globalThis.pcUiScale")]
        public static partial double UiScale();

        [JSImport("globalThis.pcRead")]
        public static partial string? Read(string name);

        [JSImport("globalThis.pcWrite")]
        public static partial void Write(string name, string text);
    }
}
#endif
