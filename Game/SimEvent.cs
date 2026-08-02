using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace GameProject {
    public enum SimEventKind {
        Shot,
        Hit,
        Kill,
        Leak,
        TowerPickedUp,
        TowerLanded,
        TowerShoved,
        TowerRetyped,
        LaneTelegraphed,
        LaneLive,
        LaneGone,
        CoreDestroyed,
        NodeAppeared,
        NodeGone,
        UpgradeTaken,
        SendArrived,
        WaveStart,
        WaveCleared,
        GameOver,
    }

    /// <summary>How well a hit landed, which is what tells the player they picked the right tower.</summary>
    public enum HitQuality { Weak, Normal, Good }

    /// <summary>
    /// What one spend of the Send meter drops on the other board. A lane is pressure on the map,
    /// a pack is pressure on one counter, so the two spends ask different questions. It lives with
    /// the simulation rather than with the transport, since <see cref="World.ReceiveSend"/> is what
    /// gives it meaning and the relay only ever forwards the word.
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
    /// Something that happened this frame. The view diffs <see cref="World"/> for state that
    /// persists and drains these for the rest, since a hit or a shot has nothing to diff against
    /// by the time the next frame runs.
    /// </summary>
    public readonly record struct SimEvent(
        SimEventKind Kind,
        Vector2 At,
        float Amount = 0f,
        HitQuality Quality = HitQuality.Normal,
        int Id = 0,
        Vector2 To = default);

    /// <summary>One frame's worth of events, refilled by <see cref="World.Update"/>.</summary>
    public class EventQueue {
        readonly List<SimEvent> _events = [];

        public IReadOnlyList<SimEvent> All => _events;

        public void Add(SimEvent e) => _events.Add(e);
        public void Clear() => _events.Clear();
    }
}
