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
