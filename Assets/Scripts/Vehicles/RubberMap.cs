using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CrashSim.SoftBodyPhysics;

namespace CrashSim.Vehicles
{
    /// <summary>
    /// Rubber laid down on the road. A tyre that slides (a lock-up, wheelspin, a drift, a burnout) wears rubber off in
    /// proportion to the work it does sliding, and that rubber stays where it fell: as the black marks that follow the
    /// wheel's actual path, and as a layer that a tyre running over it loses grip on. One quick drift leaves a mark
    /// but hardly any rubber in any one place; a burnout, or many slides through the same spot, builds up a slippery
    /// patch. Rubber and marks fade slowly (minutes), and only the places that have rubber are stored.
    /// </summary>
    public sealed class RubberMap
    {
        /// <summary>Grid cell, m.</summary>
        public const float Cell = 0.35f;
        /// <summary>Sliding work, J, that leaves one unit of rubber in a cell.</summary>
        public const float WorkPerUnit = 100000f;
        /// <summary>How long it takes for half of the rubber to wear away or be swept off, s.</summary>
        public float HalfLife = 900f;
        /// <summary>The most a rubber-covered surface takes off a tyre's grip, and how much rubber does most of that.</summary>
        public const float MaxSlip = 0.4f, Saturation = 0.6f;
        /// <summary>Marks kept for the screen (the oldest go first).</summary>
        public const int MaxMarks = 6000;

        struct Patch { public float Amount; public double Time; }

        /// <summary>One stretch of black mark: from, to (on the road), width and how dark.</summary>
        public struct Mark { public Vec3 A, B; public float Width, Dark; public double Time; public int Id; }

        readonly Dictionary<long, Patch> _cells = new Dictionary<long, Patch>();
        readonly World _world;
        public readonly List<Mark> Marks = new List<Mark>();
        int _nextId;
        static readonly ConditionalWeakTable<World, RubberMap> Maps = new ConditionalWeakTable<World, RubberMap>();

        public static RubberMap Of(World w) { RubberMap m; return w != null && Maps.TryGetValue(w, out m) ? m : null; }

        public RubberMap(World world)
        {
            _world = world;
            Maps.Remove(world);
            Maps.Add(world, this);
        }

        public int CellCount { get { return _cells.Count; } }
        /// <summary>The id the next mark will get (a client asks for everything from an id on).</summary>
        public int NextId { get { return _nextId; } }

        static long Key(int ix, int iz) { return ((long)ix << 32) ^ (uint)iz; }

        float Decayed(Patch p) { return p.Amount * (float)Math.Pow(0.5, (_world.Time - p.Time) / HalfLife); }

        /// <summary>Rubber from <paramref name="work"/> joules of sliding at (x, z).</summary>
        public void Deposit(float x, float z, float work)
        {
            if (!(work > 0f)) return;
            int ix = (int)MathF.Floor(x / Cell), iz = (int)MathF.Floor(z / Cell);
            long k = Key(ix, iz);
            Patch p;
            float now = _cells.TryGetValue(k, out p) ? Decayed(p) : 0f;
            _cells[k] = new Patch { Amount = now + work / WorkPerUnit, Time = _world.Time };
            if (_cells.Count > 400000) Prune();
        }

        /// <summary>Rubber lying at (x, z), units.</summary>
        public float At(float x, float z)
        {
            Patch p;
            return _cells.TryGetValue(Key((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell)), out p) ? Decayed(p) : 0f;
        }

        /// <summary>How much of a tyre's grip the rubber at (x, z) takes away, 0 .. <see cref="MaxSlip"/>.</summary>
        public float SlipAt(float x, float z)
        {
            float a = At(x, z);
            return a <= 0f ? 0f : MaxSlip * (1f - MathF.Exp(-a / Saturation));
        }

        /// <summary>Adds a stretch of mark; <paramref name="dark"/> 0 .. 1.</summary>
        public void AddMark(Vec3 a, Vec3 b, float width, float dark)
        {
            Marks.Add(new Mark { A = a, B = b, Width = width, Dark = Math.Clamp(dark, 0.05f, 1f), Time = _world.Time, Id = _nextId++ });
            if (Marks.Count > MaxMarks) Marks.RemoveRange(0, Marks.Count - MaxMarks);
        }

        void Prune()
        {
            List<long> drop = new List<long>();
            foreach (KeyValuePair<long, Patch> kv in _cells) if (Decayed(kv.Value) < 0.01f) drop.Add(kv.Key);
            foreach (long k in drop) _cells.Remove(k);
        }
    }
}
