using System;
using System.Runtime.Versioning;
using GameProject;
using MonoGame.Runtime.Browser.WebGL2;

[assembly: SupportedOSPlatform("browser")]

// Only the scores are kept. Settings carries the relay url, and a copy written on a first visit
// would pin everyone who has already played to whatever relay was compiled in that day, with no
// way to move them off it. Installed before the game is built, since building it reads both.
Store.Read = name => name == Store.ScoresFile ? BrowserHost.Read(name) : null;
Store.Write = (name, text) => {
    if (name == Store.ScoresFile) BrowserHost.Write(name, text);
};

GameRoot.UiScale = Math.Clamp((float)BrowserHost.UiScale(), 1f, 8f);

await BrowserGame.RunAsync(new GameRoot());
