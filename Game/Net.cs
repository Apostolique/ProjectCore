using System.Collections.Generic;
using System.Globalization;
using Apos.Tweens;

namespace GameProject {
    /// <summary>
    /// What one spend of the Send meter drops on the other board. A lane is pressure on the
    /// map, a pack is pressure on one counter, so the two spends ask different questions.
    /// </summary>
    public enum SendKind {
        /// <summary>One more lane to defend.</summary>
        Lane,
        Swarm,
        Armored,
        Shielded,
        Boss,
    }

    /// <summary>
    /// The one seam the game talks to for online play. Everything goes through a relay, so a
    /// desktop player and a browser player are in the same pool and neither needs a reachable
    /// address. The relay never reads a game message, it only forwards it to the other seat.
    /// </summary>
    /// <remarks>
    /// Versus, so both boards run their own simulation and nothing has to stay in step. Only
    /// discrete events cross the wire: a send, a state line for the opponent strip, and the
    /// line that says a board is done. Incoming sends land in a queue that the game drains
    /// with <see cref="TakeIncoming"/> rather than being applied from in here, so the
    /// simulation is only ever touched by the game loop.
    /// </remarks>
    public static class Net {
        public enum Mode {
            /// <summary>One board, no opponent.</summary>
            Offline,
            /// <summary>Dialing the relay.</summary>
            Connecting,
            /// <summary>Holding a code, no opponent yet.</summary>
            Waiting,
            /// <summary>In the matchmaking queue.</summary>
            Searching,
            /// <summary>Opponent present.</summary>
            Playing,
        }

        /// <summary>Floor on how often a state line goes out, which puts it near 2 Hz.</summary>
        const long StateIntervalMS = 500;

        static readonly RelayClient _client = new();

        static List<SendKind> _incoming = [];
        static List<SendKind> _drained = [];

        static (int Cores, int Wave, int Score)? _sentState;
        static long _lastStateMS;
        static bool _matchStarted;

        public static Mode Status { get; private set; } = Mode.Offline;
        public static string Code { get; private set; } = "";
        /// <summary>Which seat the relay handed out. Versus is symmetric, so this is only a
        /// tie-break if something ever needs one.</summary>
        public static bool IsHost { get; private set; }
        public static string? Error { get; private set; }

        public static bool IsOnline => Status != Mode.Offline;
        public static bool HasPeer => Status == Mode.Playing;

        /// <summary>Cores the opponent still has, off their last state line.</summary>
        public static int OpponentCores { get; private set; }
        public static int OpponentWave { get; private set; }
        public static int OpponentScore { get; private set; }
        /// <summary>Their board is done. Their score is final at that point.</summary>
        public static bool OpponentIsOver { get; private set; }

        public static void HostGame() {
            Start();
            _client.Send("host");
        }

        public static void JoinGame(string code) {
            Start();
            _client.Send($"join {code}");
        }

        public static void FindMatch() {
            Start();
            _client.Send("queue");
            Status = Mode.Searching;
        }

        public static void Disconnect() {
            _client.Close();
            Status = Mode.Offline;
            Code = "";
            IsHost = false;
            Error = null;
            Forget();
        }

        static void Start() {
            _client.Connect(GameRoot.Settings.RelayUrl);
            Status = Mode.Connecting;
            Code = "";
            IsHost = false;
            Error = null;
            Forget();
        }

        static void Forget() {
            _incoming.Clear();
            _drained.Clear();
            _sentState = null;
            _matchStarted = false;
            OpponentCores = 0;
            OpponentWave = 0;
            OpponentScore = 0;
            OpponentIsOver = false;
        }

        public static void PollEvents() {
            if (Status == Mode.Offline) return;

            if (_client.State == RelayClient.Status.Failed) {
                Error = _client.Error;
                _client.Close();
                Status = Mode.Offline;
                Code = "";
                return;
            }

            while (_client.TryRead(out string line)) Handle(line);
        }

        /// <summary>
        /// The sends that arrived since the last call, oldest first. The list is reused, so
        /// read what's in it before calling this again.
        /// </summary>
        public static IReadOnlyList<SendKind> TakeIncoming() {
            (_incoming, _drained) = (_drained, _incoming);
            _incoming.Clear();
            return _drained;
        }

        /// <summary>True once per match, on the frame the second seat fills. That's the cue to
        /// start both boards from scratch.</summary>
        public static bool TakeMatchStarted() {
            bool started = _matchStarted;
            _matchStarted = false;
            return started;
        }

        /// <summary>Spends a send on the opponent's board.</summary>
        public static void Send(SendKind kind) {
            if (HasPeer) _client.Send($"msg send {Token(kind)}");
        }

        /// <summary>
        /// Safe to call every frame. Nothing goes out faster than <see cref="StateIntervalMS"/>
        /// or while the three numbers hold still, so a paused board costs nothing.
        /// </summary>
        public static void SendState(int cores, int wave, int score) {
            if (!HasPeer) return;

            var now = (cores, wave, score);
            if (_sentState == now) return;

            long ms = TweenHelper.TotalMS;
            if (_sentState != null && ms - _lastStateMS < StateIntervalMS) return;

            _sentState = now;
            _lastStateMS = ms;
            _client.Send($"msg state {cores} {wave} {score}");
        }

        public static void SendOver(int score) {
            if (HasPeer) _client.Send($"msg over {score}");
        }

        /// <summary>What a pack sends, or null for <see cref="SendKind.Lane"/>, which isn't
        /// one.</summary>
        public static MinionKind? MinionFor(SendKind kind) => kind switch {
            SendKind.Swarm => MinionKind.Swarm,
            SendKind.Armored => MinionKind.Armored,
            SendKind.Shielded => MinionKind.Shielded,
            SendKind.Boss => MinionKind.Boss,
            _ => null,
        };

        static void Handle(string line) {
            (string verb, string rest) = SplitFirst(line);

            switch (verb) {
                case "hosted":
                    Code = rest;
                    IsHost = true;
                    Status = Mode.Waiting;
                    break;

                case "joined":
                    // The seat is ours, but the other one may still be empty: the relay keeps
                    // a code alive after its host drops, so joining doesn't imply an opponent.
                    Code = rest;
                    IsHost = false;
                    Status = Mode.Waiting;
                    break;

                case "matched": {
                    (string code, string role) = SplitFirst(rest);
                    Code = code;
                    IsHost = role == "host";
                    // Matchmaking puts both seats in at once, so there's no peer line coming.
                    Status = Mode.Playing;
                    Begin();
                    break;
                }

                case "searching":
                    Status = Mode.Searching;
                    break;

                case "peer":
                    if (rest == "in") {
                        Status = Mode.Playing;
                        Begin();
                    } else {
                        Status = Mode.Waiting;
                        Forget();
                    }
                    break;

                case "msg":
                    Receive(rest);
                    break;

                case "error":
                    Error = rest;
                    _client.Close();
                    Status = Mode.Offline;
                    Code = "";
                    break;
            }
        }

        static void Begin() {
            Forget();
            _matchStarted = true;
        }

        static void Receive(string payload) {
            (string kind, string rest) = SplitFirst(payload);

            switch (kind) {
                case "send": {
                    SendKind? sent = ParseKind(rest.Trim());
                    if (sent != null) _incoming.Add(sent.Value);
                    break;
                }

                case "state": {
                    (string a, string tail) = SplitFirst(rest);
                    (string b, string c) = SplitFirst(tail);
                    if (TryInt(a, out int cores) && TryInt(b, out int wave) && TryInt(c, out int score)) {
                        OpponentCores = cores;
                        OpponentWave = wave;
                        OpponentScore = score;
                    }
                    break;
                }

                case "over":
                    if (TryInt(rest, out int final)) OpponentScore = final;
                    OpponentIsOver = true;
                    break;
            }
        }

        static string Token(SendKind kind) => kind switch {
            SendKind.Lane => "lane",
            SendKind.Swarm => "swarm",
            SendKind.Armored => "armored",
            SendKind.Shielded => "shielded",
            _ => "boss",
        };

        static SendKind? ParseKind(string token) => token switch {
            "lane" => SendKind.Lane,
            "swarm" => SendKind.Swarm,
            "armored" => SendKind.Armored,
            "shielded" => SendKind.Shielded,
            "boss" => SendKind.Boss,
            _ => null,
        };

        static bool TryInt(string s, out int value) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        static (string Head, string Tail) SplitFirst(string s) {
            int space = s.IndexOf(' ');
            return space < 0 ? (s, "") : (s[..space], s[(space + 1)..]);
        }
    }
}
