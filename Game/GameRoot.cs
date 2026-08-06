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
        /// <summary>Pixels the pointer has to travel before a press counts as a drag rather than
        /// a click, which is what lets one code path serve both.</summary>
        const float DragSlop = 6f;
        /// <summary>The same threshold for a finger. A contact is a patch rather than a point and
        /// the reported center wanders across it, so a mouse's threshold would turn a great many
        /// taps into one pixel drags and place the tower instead of keeping it in hand.</summary>
        const float TouchSlop = 16f;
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

            _hold = new HoldCondition(_click, Radial.HoldMS);
        }

        public static Settings Settings { get; private set; } = new();
        public static Scores Scores { get; private set; } = new();

        /// <summary>Back buffer pixels per game unit. The browser host sets it; everything else
        /// leaves it at 1.</summary>
        /// A phone's screen has about three real pixels per CSS pixel, and the browser build
        /// renders at the real count so the board doesn't come out soft. That would shrink the
        /// hud to a third of its size, since <see cref="Layout.HudHeight"/> and every font size
        /// here are absolute, so the game keeps working in CSS pixels and hands the scale to the
        /// view matrix instead. Apos.Shapes draws analytically, so the shapes stay sharp under it
        /// rather than being magnified.
        public static float UiScale = 1f;

        /// <summary>Back buffer the browser host wants, in device pixels. Null everywhere else.</summary>
        /// KNI resizes the canvas back to the CSS size whenever the window changes, so the back
        /// buffer has to be put back alongside it or the two disagree and the game draws into a
        /// corner of its own canvas.
        public static Point? BackBuffer;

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
            InputHelper.UpdateSetup(gameTime);
            TweenHelper.UpdateSetup(gameTime);

            if (BackBuffer is Point target && target.X > 0 && target.Y > 0 &&
                (_graphics.PreferredBackBufferWidth != target.X || _graphics.PreferredBackBufferHeight != target.Y)) {
                _graphics.PreferredBackBufferWidth = target.X;
                _graphics.PreferredBackBufferHeight = target.Y;
                _graphics.ApplyChanges();
            }

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            // Two layouts from here down. The screen one is where the window's furniture lives and
            // never moves; the board one is the same board seen through the camera, and everything
            // that hit tests a hex goes through it.
            Layout screen = CurrentLayout();
            Vector2 view = ViewSize;

            Net.PollEvents();
            if (Net.TakeMatchStarted()) Restart();
            foreach (SendKind kind in Net.TakeIncoming()) _world.ReceiveSend(kind);

            // One click for the mouse and the touch screen together, so every panel below and the
            // board itself read the same boolean whichever one the player is using.
            bool clicked = _click.Pressed();

            if (KeyboardCondition.Pressed(Keys.O)) _lobby.Toggle();
            // Read before Update for the same reason as the offer below: a click that closes a
            // panel must not also land on the board behind it.
            bool lobbyOpen = _lobby.IsOpen;
            _lobby.Update(view.X, view.Y, Mouse, clicked);

            if (!lobbyOpen) {
                SendKind? send = _sendBar.Update(_world, screen, view, Mouse, clicked);
                if (send != null && _world.SpendSend(send.Value)) {
                    Net.Send(send.Value);
                    _assets.Play(Sfx.Break, 0.4f);
                }

                switch (_controls.Update(screen, view, _world, Mouse, clicked, _camera.Moved)) {
                    case ControlAction.Restart: Restart(); break;
                    case ControlAction.Pause: _paused = !_paused; break;
                    case ControlAction.Versus: _lobby.Toggle(); break;
                    case ControlAction.Fit: _camera.Fit(); break;
                }
            }

            // The panel that reports the run carries its own way to start another one, since a
            // phone has no R to press. The lobby draws over it, so a click there is the lobby's.
            if (!lobbyOpen && _world.IsOver && clicked && Leaderboard.AgainHit(Mouse)) Restart();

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
                if (_upgrades.Update(_world, screen, Mouse, clicked) != null) {
                    _assets.Play(Sfx.Ice, 0.5f);
                }
            }

            // Before the board reads anything, so a hit test this frame uses the view the player
            // is looking at rather than the one from before the pinch moved it. A two finger
            // gesture never starts on top of a carried tower, which is what boardIdle says.
            _camera.Update(screen, view,
                !lobbyOpen && !offerOpen && _mode != Drag.Radial,
                _mode is Drag.None or Drag.Boxing);
            Layout board = _camera.Apply(screen);

            // A panel stops time, a strip of buttons doesn't. Slow motion is latched by tapping
            // the button and the pointer then sits on it, so gating this the way board input is
            // gated would end the slow the moment it started.
            if (!lobbyOpen && !offerOpen) {
                HandleFocus(dt);
            } else {
                _slow = false;
                _controls.Reset();
                // A panel opening mid-drag is the moment the board stops hearing the pointer, so
                // the drag resolves here rather than waiting for a release that never arrives.
                InterruptDrag();
            }

            // The camera claims its two contacts, but the board reads an untracked condition that
            // can't see a claim, so the gesture has to be kept off it here. A box being dragged
            // when the second finger lands is dropped rather than finished.
            if (_camera.Gesturing) InterruptDrag();

            // A gesture already under way owns the pointer until it is released, so the strips
            // don't get to gate it. They gate a press that starts on them, which is what stops a
            // tap on a button also landing on the board, but once something is being dragged or a
            // ring is open the release has to be heard wherever it happens. Without this a release
            // over the side buttons is never read, and on touch the pointer stays parked there
            // afterwards, so the drag waits forever for a release that already happened.
            // Drag.Held is deliberately not one of these: the pointer is up, so the next tap is a
            // new press and a button is entitled to it.
            bool gestureDown = _mode is Drag.Carrying or Drag.Boxing or Drag.Radial;
            bool boardHears = gestureDown || (!_sendBar.Consumed && !_controls.Consumed);

            if (!lobbyOpen && !offerOpen && !_camera.Gesturing && boardHears) {
                if (KeyboardCondition.Pressed(Keys.Escape) && _mode == Drag.None && !_selection.Any) Exit();
                if (KeyboardCondition.Pressed(Keys.R)) Restart();
                if (KeyboardCondition.Pressed(Keys.Space)) _paused = !_paused;

                HandleInput(board, clicked);
            }

            float scale = _paused || lobbyOpen || _world.IsOver ? 0f : (_slow ? SlowScale : 1f);
            _world.Update(dt * scale);

            // Throttled to about 2 Hz inside Net, and skipped entirely when nothing changed.
            Net.SendState(_world.Cores.Count(c => c.Alive), _world.Wave, _world.Score);

            PlayAudio();
            _assets.Duck = _slow ? 0.55f : 1f;
            _assets.Update(dt);
            _view.Sync(_world, board, dt);

            InputHelper.UpdateCleanup();
            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime) {
            GraphicsDevice.Clear(WorldView.Background);
            Layout screen = CurrentLayout();
            Layout board = _camera.Apply(screen);
            Vector2 view = ViewSize;

            _sb.Begin(view: Matrix.CreateScale(UiScale, UiScale, 1f));
            _view.Draw(_sb, _assets.Font, _world, board);
            Tower? carried = _mode is Drag.Carrying or Drag.Held ? _selection.Primary : null;
            Hex cursor = board.Pick(Mouse);
            bool boxing = _mode == Drag.Boxing && _dragMoved;
            Hud.Draw(_sb, _assets.Font, _world, board, screen,
                new HudState(_focus, _paused, _slow, Hovered(board), carried,
                    cursor, carried != null && _world.CanPlace(cursor, carried),
                    _selection.Towers, boxing ? _pressAt : null, boxing ? Mouse : null));
            // Over the hud, since the ring belongs to the tower under it and the range tint would
            // otherwise show through the wedges. The wait draws on the tower being held rather
            // than under the pointer, which is where it will open.
            if (_holdProgress > 0f && _selection.Primary is Tower held) {
                Radial.DrawProgress(_sb, board, board.CenterOf(held.Axial), _holdProgress);
            }

            _controls.Draw(_sb, _assets.Font, _world, screen, _paused, _slow);
            _sendBar.Draw(_sb, _assets.Font, _world, screen, view);
            // After the strips, since a ring opened on a tower near the edge reaches over them and
            // a wedge hidden behind a button is a wedge that looks unpickable. Drawn off the mode
            // rather than off the ring's own flag, so a ring can never outlive the gesture.
            if (_mode == Drag.Radial) _radial.Draw(_sb, _assets.Font, board, Mouse);
            _upgrades.Draw(_sb, _assets.Font, _world, screen);
            Leaderboard.Draw(_sb, _assets.Font, _world, screen, Scores, _lastRun, view.X, view.Y);
            _lobby.Draw(_sb, _assets.Font, view.X, view.Y);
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
            Vector2 v = ViewSize;
            return Layout.Fit(v.X, v.Y, World.Cols, World.Rows);
        }

        /// <summary>The window in game units, which is CSS pixels in the browser and real pixels
        /// everywhere else.</summary>
        Vector2 ViewSize {
            get {
                Viewport v = GraphicsDevice.Viewport;
                return new Vector2(v.Width, v.Height) / UiScale;
            }
        }

        /// No division here. The canvas is denser than its own css size, and KNI reports both the
        /// mouse and touch against that css size, so a pointer already arrives in the units the
        /// layout works in.
        static Vector2 Mouse => Pointer.Position;

        static float Slop => Pointer.Source == PointerSource.Touch ? TouchSlop : DragSlop;

        Tower? Hovered(Layout layout) {
            Hex h = layout.Pick(Mouse);
            return World.InBounds(h) ? _world.TowerAt(h) : null;
        }

        void Restart() {
            _world = new World(Environment.TickCount);
            _view = new WorldView();
            _selection.Clear();
            _origins.Clear();
            CloseRadial();
            _controls.Reset();
            // A new board wants to be seen whole before the first tower goes down, and the pan
            // would otherwise be pointing at a region of a run that no longer exists.
            _camera.Fit();
            _mode = Drag.None;
            _paused = false;
            _focus = 1f;
            _lastRun = null;
        }

        void HandleFocus(float dt) {
            // Shift while it's down, or the button until it's tapped again. A finger that is
            // holding a modifier is a finger that isn't dragging a tower, which is the whole
            // reason to have the second form.
            bool want = KeyboardCondition.Held(Keys.LeftShift) || KeyboardCondition.Held(Keys.RightShift)
                || _controls.SlowLatched;
            _slow = want && _focus > 0f && !_paused && !_world.IsOver;

            // Held it costs, released it comes back slower than it went, so slow motion is a
            // thing you spend rather than a thing you leave on.
            _focus = Math.Clamp(_focus + (_slow ? -FocusDrain : FocusRefill) * dt, 0f, 1f);
            _controls.Settle(_focus, _paused, _world.IsOver);
        }

        void HandleInput(Layout layout, bool clicked) {
            _selection.Prune(_world);

            // The ring belongs to Drag.Radial and to nothing else. Plenty of things end a drag
            // without going through the release that closes it, and the ring has no way to know,
            // so it gets repaired here in one place rather than at each of them. That is the same
            // reasoning as SettleCarried below.
            if (_mode != Drag.Radial) CloseRadial();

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
                CloseRadial();
                _mode = Drag.None;
                _selection.Clear();
                return;
            }

            if (clicked) {
                OnPress(layout, hex, onBoard, shift);
                return;
            }

            if (_click.Held() && Vector2.Distance(_pressAt, Mouse) > Slop) {
                _dragMoved = true;
            }

            TrackHold(layout);

            if (!_click.Released()) return;

            // The ring resolves on the release that ends the press that opened it, so the whole
            // thing is one gesture. Letting go in the middle picks nothing.
            if (_mode == Drag.Radial) {
                TowerKind? kind = _radial.Pick(layout, Mouse);
                if (kind != null) Retype(_radial.At, kind.Value);
                CloseRadial();
                // Same as a move: the retype is the order, and the ring outliving it would say
                // another one is pending.
                Finish();
                return;
            }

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
            // A release can still go missing without a panel to blame: the pointer sitting on the
            // send bar as the button comes up eats one, since the bar gates the board for that
            // frame. Both drag states below need the pointer down, so a pointer that is up with no
            // release to show for it means the drag already ended somewhere this never saw. Asking
            // for the release matters: on the frame it does arrive the button is already up, and
            // treating that as a missing release would settle the drag just before the code that
            // resolves it runs.
            //
            // Losing the window used to be the other half of this, hand rolling what is now
            // Apos.Input's own focus rule. A condition reports a release of its own when the game
            // goes inactive as of 3.0.0, so that case arrives here as an ordinary release and this
            // no longer stands in for it.
            if (!_click.Held() && !_click.Released()) {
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
            else if (_mode == Drag.Radial) {
                // A ring picks on release, and this is the release having gone missing. Picking
                // whatever the pointer happened to be over would retype a tower nobody chose.
                CloseRadial();
                _mode = Drag.None;
            }
        }

        /// <summary>
        /// Watches a press that hasn't moved and opens the type ring once it has been held long
        /// enough. Only polled while that's still possible, so the moment the press turns into a
        /// drag the hold goes unpolled and starts over, which is Apos.Input's contiguity rule
        /// doing the cancelling rather than a flag here.
        /// </summary>
        void TrackHold(Layout layout) {
            if (_mode != Drag.Carrying || _dragMoved || _selection.Count != 1) {
                _holdProgress = 0f;
                return;
            }

            _holdProgress = _hold.Progress;
            if (!_hold.Pressed()) return;

            Tower t = _selection.Towers[0];
            // Put it back down first. It never left its hex, only a landing moves one, so this is
            // Release rather than Cancel: there is nothing to undo and a settle would charge the
            // player for opening a menu.
            t.Release();
            _radial.Open(t.At, layout.CenterOf(t.Axial));
            _mode = Drag.Radial;
            _holdProgress = 0f;
            _assets.Play(Sfx.Robot, 0.3f);
        }

        void CloseRadial() {
            _radial.Close();
            _holdProgress = 0f;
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
                Finish();
                return;
            }

            _selection.MoveTo(_world, _anchor, hex);
            _assets.Play(Sfx.Ice, 0.3f);
            Finish();
        }

        /// <summary>
        /// Ends an order, and drops the selection with it.
        /// </summary>
        /// <remarks>
        /// The ring on a selected tower says the next order applies to it, and after a move that
        /// was a promise the board would not keep: the tap that looks like it should move them
        /// again lands on empty ground, which is a box select, and a box select that never moved
        /// clears the selection instead. Leaving the ring up made the second tap read as the game
        /// dropping an order rather than as the order having already finished.
        /// A tower placed under the pointer is still what `Q`, `W` and `E` retype, since Retype
        /// falls back to the tower being pointed at when nothing is selected. Only a group loses
        /// its retype-after-move, and double clicking one of them takes the whole kind back.
        /// </remarks>
        void Finish() {
            _mode = Drag.None;
            _selection.Clear();
            _origins.Clear();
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
            /// The type ring is up, waiting for the release that picks off it.
            Radial,
        }

        /// One press for both devices. Everything the game does with a click goes through this,
        /// so nothing below has to know which one it was.
        readonly ICondition _click =
            new AnyCondition(
                new MouseCondition(MouseButton.LeftButton),
                new TouchCondition()
            );

        /// The same press held still. Wrapping the click rather than a button is what makes the
        /// type ring work off a finger, a mouse, or anything else that lands in _click.
        readonly HoldCondition _hold;

        readonly Selection _selection = new();
        readonly Radial _radial = new();
        readonly Camera _camera = new();
        readonly Controls _controls = new();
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
        float _holdProgress;
        bool _dragMoved;
        bool _paused;
        bool _slow;
        float _focus = 1f;
        float _elapsed;
        float _offerIdle;
        bool _unattended;
    }
}
