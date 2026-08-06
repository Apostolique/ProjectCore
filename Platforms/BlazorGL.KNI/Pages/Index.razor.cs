using System;
using Microsoft.JSInterop;
using Microsoft.Xna.Framework;

namespace GameProject.Pages {
    public partial class Index {
        Game? _game;

        protected override void OnAfterRender(bool firstRender) {
            base.OnAfterRender(firstRender);

            if (firstRender) {
                JsRuntime.InvokeAsync<object>("initRenderJS", DotNetObjectReference.Create(this));
            }
        }

        [JSInvokable]
        public void TickDotNet() {
            // The page sizes the canvas in device pixels, and this is how much denser that made
            // it plus the size the back buffer has to match. Read every frame rather than once,
            // since a rotation or a browser zoom moves it and KNI resets the canvas whenever the
            // window resizes. The call is in-process under WASM, so it costs no round trip.
            if (JsRuntime is IJSInProcessRuntime js) {
                GameRoot.UiScale = Math.Clamp(js.Invoke<float>("pcUiScale"), 1f, 8f);
                GameRoot.BackBuffer = new Point(
                    js.Invoke<int>("pcBackBufferWidth"),
                    js.Invoke<int>("pcBackBufferHeight"));
            }

            // init game
            if (_game == null) {
                // Before the constructor, which is what loads both files.
                InstallStore();
                _game = new GameRoot();
                _game.Run();
            }

            // run gameloop
            _game.Tick();
        }

        /// <summary>
        /// Keeps the scores in localStorage, since there is no directory to write next to in a
        /// browser. Only the scores. Settings carries the relay url, and a copy written on a first
        /// visit would pin everyone who has already played to whatever relay was compiled in that
        /// day, with no way to move them off it.
        /// </summary>
        void InstallStore() {
            if (JsRuntime is not IJSInProcessRuntime js) return;

            // itch serves every html5 game off one origin, so the key says which game it is.
            const string prefix = "projectcore/";

            Store.Read = name =>
                name == Store.ScoresFile ? js.Invoke<string?>("localStorage.getItem", prefix + name) : null;
            Store.Write = (name, text) => {
                if (name == Store.ScoresFile) js.InvokeVoid("localStorage.setItem", prefix + name, text);
            };
        }
    }
}
