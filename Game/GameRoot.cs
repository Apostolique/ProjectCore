using System;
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
        }

        protected override void Initialize() {
            Capture.ReadSchedule();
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
            _assets = new AssetManager(Content);
            _assets.SetTrack(Track.Break);
        }

        protected override void Update(GameTime gameTime) {
            InputHelper.UpdateSetup();
            TweenHelper.UpdateSetup(gameTime);

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            Layout layout = CurrentLayout();

            if (KeyboardCondition.Pressed(Keys.Escape) && _carried == null && !_world.IsOver) Exit();
            if (KeyboardCondition.Pressed(Keys.R)) Restart();
            if (KeyboardCondition.Pressed(Keys.Space)) _paused = !_paused;

            HandleFocus(dt);
            HandleInput(layout);

            float scale = _paused || _world.IsOver ? 0f : (_slow ? SlowScale : 1f);
            _world.Update(dt * scale);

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
            Hud.Draw(_sb, _assets.Font, _world, layout,
                new HudState(_focus, _paused, _slow, Hovered(layout), _carried));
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
            _carried = null;
            _paused = false;
            _focus = 1f;
        }

        void HandleFocus(float dt) {
            bool want = KeyboardCondition.Held(Keys.LeftShift) || KeyboardCondition.Held(Keys.RightShift);
            _slow = want && _focus > 0f && !_paused && !_world.IsOver;

            // Held it costs, released it comes back slower than it went, so slow motion is a
            // thing you spend rather than a thing you leave on.
            _focus = Math.Clamp(_focus + (_slow ? -FocusDrain : FocusRefill) * dt, 0f, 1f);
        }

        void HandleInput(Layout layout) {
            if (_world.IsOver) return;

            Hex hex = layout.Pick(Mouse);
            bool onBoard = World.InBounds(hex);

            if (KeyboardCondition.Pressed(Keys.Q)) Retype(hex, TowerKind.Shotgun);
            if (KeyboardCondition.Pressed(Keys.W)) Retype(hex, TowerKind.Sniper);
            if (KeyboardCondition.Pressed(Keys.E)) Retype(hex, TowerKind.Flamethrower);

            if (MouseCondition.Pressed(MouseButton.RightButton) && _carried == null && onBoard) {
                Tower? t = _world.TowerAt(hex);
                if (t != null) Retype(hex, (TowerKind)(((int)t.Kind + 1) % 3));
            }

            if (KeyboardCondition.Pressed(Keys.Escape) && _carried != null) {
                _carried.Land(_carriedFrom);
                _carried = null;
                return;
            }

            if (MouseCondition.Pressed(MouseButton.LeftButton)) {
                _pressAt = Mouse;
                _dragMoved = false;

                if (_carried == null) {
                    Tower? t = onBoard ? _world.TowerAt(hex) : null;
                    if (t != null && t.Stun <= 0f) {
                        _carried = t;
                        _carriedFrom = t.At;
                        t.PickUp();
                        _assets.Play(Sfx.Robot, 0.35f);
                    }
                } else {
                    TryPlace(hex, onBoard);
                }
                return;
            }

            if (_carried == null) return;

            if (MouseCondition.Held(MouseButton.LeftButton) && Vector2.Distance(_pressAt, Mouse) > DragSlop) {
                _dragMoved = true;
            }

            // A release that never moved leaves the tower in hand, so click-then-click works the
            // same as a drag and touch gets both for free.
            if (MouseCondition.Released(MouseButton.LeftButton) && _dragMoved) {
                if (!TryPlace(hex, onBoard)) {
                    _carried.Land(_carriedFrom);
                    _carried = null;
                }
            }
        }

        bool TryPlace(Hex hex, bool onBoard) {
            if (_carried == null) return false;
            if (!onBoard || !_world.CanPlace(hex, _carried)) {
                _assets.Play(Sfx.Error, 0.25f);
                return false;
            }

            _carried.Land(hex);
            _world.Events.Add(new SimEvent(SimEventKind.TowerLanded, _carried.Axial, Id: _carried.Id));
            _assets.Play(Sfx.Ice, 0.3f);
            _carried = null;
            return true;
        }

        void Retype(Hex hex, TowerKind kind) {
            Tower? t = _carried ?? (World.InBounds(hex) ? _world.TowerAt(hex) : null);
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
                        break;
                    case SimEventKind.WaveStart:
                        _assets.SetTrack(Track.Break);
                        break;
                }
            }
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

        Tower? _carried;
        Hex _carriedFrom;
        Vector2 _pressAt;
        bool _dragMoved;
        bool _paused;
        bool _slow;
        float _focus = 1f;
        float _elapsed;
    }
}
