using System;
using System.Collections.Generic;
using System.Linq;
using Apos.Input;
using Apos.Shapes;
using Apos.Tweens;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GameProject {
    public class GameRoot : Game {
        /// <summary>How slow time runs while Focus is held.</summary>
        const float SlowScale = 0.22f;
        const float FocusDrain = 0.5f;
        const float FocusRefill = 0.28f;
        /// <summary>Pixels the mouse has to travel before a press counts as a drag rather than
        /// a click, which is what lets one code path serve both.</summary>
        const float DragSlop = 6f;
        const float DoubleClickTime = 0.35f;

        public GameRoot() {
            _graphics = new GraphicsDeviceManager(this) {
#if KNI
                GraphicsProfile = GraphicsProfile.FL10_0
#else
                GraphicsProfile = GraphicsProfile.HiDef
#endif
            };
            Content.RootDirectory = "Content";
            IsMouseVisible = true;
            Window.AllowUserResizing = true;

            Settings = Store.Load(Store.SettingsFile, JsonContext.Default.Settings);
            Scores = Store.Load(Store.ScoresFile, JsonContext.Default.Scores);
        }

        public static Settings Settings { get; private set; } = new();
        public static Scores Scores { get; private set; } = new();

        protected override void Initialize() {
            Capture.ReadSchedule();
            _unattended = Capture.Scheduled;
            _world = new World(Seed());
            _view = new WorldView();

            if (Capture.Scheduled) {
                _graphics.PreferredBackBufferWidth = 1600;
                _graphics.PreferredBackBufferHeight = 900;
                _graphics.ApplyChanges();
            }
            base.Initialize();
        }

        static int Seed() {
            string? s = Environment.GetEnvironmentVariable("PROJECTCORE_SEED");
            return int.TryParse(s, out int seed) ? seed : Environment.TickCount;
        }

        protected override void LoadContent() {
            InputHelper.Setup(this);
            _sb = new ShapeBatch(GraphicsDevice);
            _assets = new AssetManager(Content) {
                MusicVolume = Settings.MusicVolume,
                SfxVolume = Settings.SfxVolume,
            };
            _assets.SetTrack(Track.Break);
        }

        protected override void Update(GameTime gameTime) {
            InputHelper.UpdateSetup();
            TweenHelper.UpdateSetup(gameTime);

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            Layout layout = CurrentLayout();
            Viewport view = GraphicsDevice.Viewport;

            Net.PollEvents();
            if (Net.TakeMatchStarted()) Restart();
            foreach (SendKind kind in Net.TakeIncoming()) _world.ReceiveSend(kind);

            if (KeyboardCondition.Pressed(Keys.O)) _lobby.Toggle();
            // Read before Update for the same reason as the offer below: a click that closes a
            // panel must not also land on the board behind it.
            bool lobbyOpen = _lobby.IsOpen;
            _lobby.Update(view.Width, view.Height, Mouse, MouseCondition.Pressed(MouseButton.LeftButton));

            if (!lobbyOpen) {
                SendKind? send = _sendBar.Update(_world, layout, view.Width, Mouse,
                    MouseCondition.Pressed(MouseButton.LeftButton));
                if (send != null && _world.SpendSend(send.Value)) {
                    Net.Send(send.Value);
                    _assets.Play(Sfx.Break, 0.4f);
                }
            }

            // An unattended capture run has nobody to answer the offer, and the offer now freezes
            // the world, so it answers itself after long enough to have been photographed.
            if (_unattended && _upgrades.IsOpen(_world)) {
                _offerIdle += dt;
                if (_offerIdle > 2.5f) _world.SkipOffer();
            } else {
                _offerIdle = 0f;
            }

            _upgrades.Track(Mouse);
            // Taking a card clears the offer, so asking again below would let the same click
            // through to the board and place whatever was in hand on the hex under the card.
            bool offerOpen = _upgrades.IsOpen(_world);
            if (!lobbyOpen && offerOpen) {
                if (_upgrades.Update(_world, layout, Mouse, MouseCondition.Pressed(MouseButton.LeftButton)) != null) {
                    _assets.Play(Sfx.Ice, 0.5f);
                }
            }

            if (!lobbyOpen && !offerOpen && !_sendBar.Consumed) {
                if (KeyboardCondition.Pressed(Keys.Escape) && _mode == Drag.None && !_selection.Any) Exit();
                if (KeyboardCondition.Pressed(Keys.R)) Restart();
                if (KeyboardCondition.Pressed(Keys.Space)) _paused = !_paused;

                HandleFocus(dt);
                HandleInput(layout);
            } else {
                _slow = false;
                // A panel opening mid-drag is the moment the board stops hearing the mouse, so the
                // drag resolves here rather than waiting for a release that will never arrive.
                if (lobbyOpen || offerOpen) InterruptDrag();
            }

            float scale = _paused || lobbyOpen || _world.IsOver ? 0f : (_slow ? SlowScale : 1f);
            _world.Update(dt * scale);

            // Throttled to about 2 Hz inside Net, and skipped entirely when nothing changed.
            Net.SendState(_world.Cores.Count(c => c.Alive), _world.Wave, _world.Score);

            PlayAudio();
            _assets.Duck = _slow ? 0.55f : 1f;
            _assets.Update(dt);
            _view.Sync(_world, layout, dt);

            InputHelper.UpdateCleanup();
            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime) {
            GraphicsDevice.Clear(WorldView.Background);
            Layout layout = CurrentLayout();

            _sb.Begin();
            _view.Draw(_sb, _assets.Font, _world, layout);
            Tower? carried = _mode is Drag.Carrying or Drag.Held ? _selection.Primary : null;
            Hex cursor = layout.Pick(Mouse);
            bool boxing = _mode == Drag.Boxing && _dragMoved;
            Hud.Draw(_sb, _assets.Font, _world, layout,
                new HudState(_focus, _paused, _slow, Hovered(layout), carried,
                    cursor, carried != null && _world.CanPlace(cursor, carried),
                    _selection.Towers, boxing ? _pressAt : null, boxing ? Mouse : null));
            _sendBar.Draw(_sb, _assets.Font, _world, layout, GraphicsDevice.Viewport.Width);
            _upgrades.Draw(_sb, _assets.Font, _world, layout);
            Leaderboard.Draw(_sb, _assets.Font, _world, layout, Scores, _lastRun,
                GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            _lobby.Draw(_sb, _assets.Font, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            _sb.End();

            base.Draw(gameTime);

            _elapsed += (float)gameTime.ElapsedGameTime.TotalSeconds;
            string? due = Capture.Due(_elapsed);
            if (due != null) {
                Capture.Save(GraphicsDevice, due);
                if (!Capture.Scheduled) Exit();
            } else if (KeyboardCondition.Pressed(Keys.F12)) {
                Capture.Save(GraphicsDevice, $"shot-{DateTime.Now:HHmmss}.png");
            }
        }

        protected override void UnloadContent() {
            _assets?.Dispose();
            _sb?.Dispose();
        }

        Layout CurrentLayout() {
            Viewport v = GraphicsDevice.Viewport;
            return Layout.Fit(v.Width, v.Height, World.Cols, World.Rows);
        }

        Vector2 Mouse => new Vector2(InputHelper.NewMouse.X, InputHelper.NewMouse.Y);

        Tower? Hovered(Layout layout) {
            Hex h = layout.Pick(Mouse);
            return World.InBounds(h) ? _world.TowerAt(h) : null;
        }

        void Restart() {
            _world = new World(Environment.TickCount);
            _view = new WorldView();
            _selection.Clear();
            _origins.Clear();
            _mode = Drag.None;
            _paused = false;
            _focus = 1f;
            _lastRun = null;
        }

        void HandleFocus(float dt) {
            bool want = KeyboardCondition.Held(Keys.LeftShift) || KeyboardCondition.Held(Keys.RightShift);
            _slow = want && _focus > 0f && !_paused && !_world.IsOver;

            // Held it costs, released it comes back slower than it went, so slow motion is a
            // thing you spend rather than a thing you leave on.
            _focus = Math.Clamp(_focus + (_slow ? -FocusDrain : FocusRefill) * dt, 0f, 1f);
        }

        void HandleInput(Layout layout) {
            _selection.Prune(_world);
            SettleCarried();
            if (_world.IsOver) return;

            Hex hex = layout.Pick(Mouse);
            bool onBoard = World.InBounds(hex);
            bool shift = KeyboardCondition.Held(Keys.LeftShift) || KeyboardCondition.Held(Keys.RightShift);
            bool ctrl = KeyboardCondition.Held(Keys.LeftControl) || KeyboardCondition.Held(Keys.RightControl);

            HandleGroups(ctrl);

            if (KeyboardCondition.Pressed(Keys.Q)) Retype(hex, TowerKind.Shotgun);
            if (KeyboardCondition.Pressed(Keys.W)) Retype(hex, TowerKind.Sniper);
            if (KeyboardCondition.Pressed(Keys.E)) Retype(hex, TowerKind.Flamethrower);

            if (MouseCondition.Pressed(MouseButton.RightButton) && _mode == Drag.None && onBoard) {
                Tower? t = _world.TowerAt(hex);
                if (t != null) Retype(hex, (TowerKind)(((int)t.Kind + 1) % 3));
            }

            if (KeyboardCondition.Pressed(Keys.Escape)) {
                if (_mode is Drag.Carrying or Drag.Held) _selection.Cancel(_world, _origins);
                _mode = Drag.None;
                _selection.Clear();
                return;
            }

            if (MouseCondition.Pressed(MouseButton.LeftButton)) {
                OnPress(layout, hex, onBoard, shift);
                return;
            }

            if (MouseCondition.Held(MouseButton.LeftButton) && Vector2.Distance(_pressAt, Mouse) > DragSlop) {
                _dragMoved = true;
            }

            if (!MouseCondition.Released(MouseButton.LeftButton)) return;

            if (_mode == Drag.Boxing) {
                if (_dragMoved) _selection.Box(_world, layout, _pressAt, Mouse, shift);
                else if (!shift) _selection.Clear();
                _mode = Drag.None;
                return;
            }

            // A release that never moved leaves the towers in hand, so click-then-click works the
            // same as a drag and touch gets both for free.
            if (_mode == Drag.Carrying) {
                if (_dragMoved) Place(hex, onBoard);
                else _mode = Drag.Held;
            }
        }

        /// <summary>
        /// A tower is held only while the drag says so. Recalling a control group, or anything
        /// else that swapped the selection out from under a held tower, used to leave it held for
        /// the rest of the run. Repairing the invariant here covers every such path at once
        /// rather than one at a time.
        /// </summary>
        void SettleCarried() {
            // A release can go missing without a panel to blame: the window losing focus eats one,
            // and so does the cursor sitting on the send bar as the button comes up. Both drag
            // states below need the button down, so a button that is up with no release to show
            // for it means the drag already ended somewhere this never saw. Asking for the release
            // matters: on the frame it does arrive the button is already up, and treating that as
            // a missing release would settle the drag just before the code that resolves it runs.
            if (!MouseCondition.Held(MouseButton.LeftButton) && !MouseCondition.Released(MouseButton.LeftButton)) {
                InterruptDrag();
            }

            bool holding = _mode is Drag.Carrying or Drag.Held;

            // A lane going live shoves whatever is standing on it, held or not, so the board can
            // take a tower out of your hand. The drag ends there instead of undoing the shove.
            if (holding && _selection.Towers.Any(t => !t.Carried)) {
                _mode = Drag.None;
                holding = false;
            }

            if (holding) return;
            foreach (Tower t in _world.Towers) t.Release();
        }

        /// <summary>
        /// Ends a drag whose release the board never got to read. The upgrade offer opens the
        /// moment a wave clears, which lands mid-drag often enough, and it gates board input, so
        /// carrying used to wait forever for a release that had already happened.
        /// </summary>
        void InterruptDrag() {
            // Keeping it in hand preserves the move that was underway, and the next click puts it
            // down, which is the click-then-click path the game already has.
            if (_mode == Drag.Carrying) _mode = Drag.Held;
            else if (_mode == Drag.Boxing) _mode = Drag.None;
        }

        void OnPress(Layout layout, Hex hex, bool onBoard, bool shift) {
            _pressAt = Mouse;
            _dragMoved = false;

            if (_mode == Drag.Held) {
                Place(hex, onBoard);
                return;
            }

            Tower? t = onBoard ? _world.TowerAt(hex) : null;

            if (t == null) {
                _mode = Drag.Boxing;
                return;
            }

            if (shift) {
                _selection.Toggle(t);
                _mode = Drag.None;
                return;
            }

            // Double clicking a tower takes every tower of that type, so retuning all the snipers
            // is two inputs.
            if (_lastClicked == t && _elapsed - _lastClickAt < DoubleClickTime) {
                _selection.OfKind(_world, t.Kind);
                _mode = Drag.None;
                _lastClicked = null;
                return;
            }
            _lastClicked = t;
            _lastClickAt = _elapsed;

            if (!_selection.Contains(t)) _selection.Set(t);
            if (_selection.Towers.Any(x => x.Stun > 0f)) return;

            _anchor = t.At;
            _origins.Clear();
            foreach (Tower s in _selection.Towers) _origins[s.Id] = s.At;
            _selection.PickUp();
            _mode = Drag.Carrying;
            _assets.Play(Sfx.Robot, 0.35f);
        }

        void Place(Hex hex, bool onBoard) {
            if (!onBoard) {
                _selection.Cancel(_world, _origins);
                _assets.Play(Sfx.Error, 0.25f);
                _mode = Drag.None;
                return;
            }

            _selection.MoveTo(_world, _anchor, hex);
            _assets.Play(Sfx.Ice, 0.3f);
            _mode = Drag.None;
        }

        void HandleGroups(bool ctrl) {
            for (int slot = 1; slot <= Selection.Groups; slot++) {
                if (!KeyboardCondition.Pressed(Keys.D0 + slot)) continue;
                if (ctrl) _selection.Bind(slot);
                else _selection.Recall(slot, _world);
            }
        }

        void Retype(Hex hex, TowerKind kind) {
            if (_selection.Any) {
                _selection.Retype(_world, kind);
                _assets.Play(Sfx.Robot, 0.4f);
                return;
            }

            Tower? t = World.InBounds(hex) ? _world.TowerAt(hex) : null;
            if (t == null || t.Kind == kind) return;

            t.Retype(kind);
            _world.Events.Add(new SimEvent(SimEventKind.TowerRetyped, t.Axial, Id: t.Id));
            _assets.Play(Sfx.Robot, 0.4f);
        }

        void PlayAudio() {
            foreach (SimEvent e in _world.Events.All) {
                switch (e.Kind) {
                    case SimEventKind.Shot:
                        Tower? t = FindTower(e.Id);
                        if (t?.Kind == TowerKind.Sniper) _assets.Play(Sfx.Sniper, 0.5f);
                        else if (t?.Kind == TowerKind.Shotgun) _assets.Play(Sfx.Shotgun, 0.2f);
                        break;
                    case SimEventKind.Kill:
                        _assets.Play(Sfx.Death, e.Id == (int)MinionKind.Boss ? 1f : 0.22f);
                        break;
                    case SimEventKind.Leak:
                        _assets.Play(Sfx.Break, 0.7f);
                        break;
                    case SimEventKind.TowerShoved:
                        _assets.Play(Sfx.Ice, 0.5f);
                        break;
                    case SimEventKind.LaneLive:
                        _assets.Play(Sfx.Robot, 0.5f);
                        break;
                    case SimEventKind.CoreDestroyed:
                        _assets.Play(Sfx.Break, 1f);
                        break;
                    case SimEventKind.GameOver:
                        _assets.SetTrack(Track.Abstract);
                        RecordRun();
                        break;
                    case SimEventKind.WaveStart:
                        _assets.SetTrack(Track.Break);
                        break;
                }
            }
        }

        void RecordRun() {
            Net.SendOver(_world.Score);
            // The panel marks this run in the table, and Scores sorts and trims, so the instance
            // is what identifies it rather than the rank it had going in.
            _lastRun = new Run {
                Wave = _world.Wave,
                Score = _world.Score,
                Kills = _world.Kills,
                Date = DateTime.Now.ToString("yyyy-MM-dd"),
            };
            Scores.Add(_lastRun);
            Store.Save(Store.ScoresFile, Scores, JsonContext.Default.Scores);
        }

        Tower? FindTower(int id) {
            foreach (Tower t in _world.Towers) {
                if (t.Id == id) return t;
            }
            return null;
        }

        readonly GraphicsDeviceManager _graphics;
        ShapeBatch _sb = null!;
        AssetManager _assets = null!;
        World _world = null!;
        WorldView _view = null!;

        enum Drag {
            None,
            /// The button is down and the selection is in hand.
            Carrying,
            /// Picked up by a click that never moved, waiting for the click that puts it down.
            Held,
            Boxing,
        }

        readonly Selection _selection = new();
        readonly Lobby _lobby = new();
        readonly UpgradePanel _upgrades = new();
        readonly SendBar _sendBar = new();
        readonly Dictionary<int, Hex> _origins = [];
        Drag _mode = Drag.None;
        Hex _anchor;
        Tower? _lastClicked;
        Run? _lastRun;
        float _lastClickAt;
        Vector2 _pressAt;
        bool _dragMoved;
        bool _paused;
        bool _slow;
        float _focus = 1f;
        float _elapsed;
        float _offerIdle;
        bool _unattended;
    }
}
