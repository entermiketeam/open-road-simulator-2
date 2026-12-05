namespace CrashSim.SoftBodyPhysics
{
    public enum BeamKind : byte
    {
        /// <summary>Resists both tension and compression.</summary>
        Normal = 0,
        /// <summary>Resists compression only (bump stops, panels resting on each other).</summary>
        Support = 1,
        /// <summary>Resists tension only (check straps, cables, tethers).</summary>
        Strap = 2,
    }

    /// <summary>
    /// One structural link between two nodes. Every beam carries its own stiffness, damping,
    /// yield and break limits, so two beams of the same material can still age differently.
    /// </summary>
    public struct Beam
    {
        public int A, B;
        /// <summary>Current rest length, m. Changes permanently when the beam yields.</summary>
        public float Rest;
        /// <summary>Rest length as built, m.</summary>
        public float Rest0;
        /// <summary>Stiffness, N/m.</summary>
        public float K;
        /// <summary>Damping, N*s/m.</summary>
        public float C;
        /// <summary>Elastic force limit in tension, N. Above it the beam stretches permanently.</summary>
        public float YieldT;
        /// <summary>Elastic force limit in compression, N. Above it the beam shortens permanently.</summary>
        public float YieldC;
        /// <summary>Work hardening: the yield limits grow by this fraction per unit of accumulated plastic strain.</summary>
        public float Hardening;
        /// <summary>Permanent elongation (fraction of Rest0) at which the beam tears.</summary>
        public float BreakStrainT;
        /// <summary>Permanent shortening (fraction of Rest0) at which the beam fails.</summary>
        public float BreakStrainC;
        /// <summary>Instantaneous force at which the beam snaps, N. For brittle links: latches, clips, welds.</summary>
        public float BreakForce;
        /// <summary>The rest length cannot shrink below Rest0 * MinRatio (material fully compacted).</summary>
        public float MinRatio;
        /// <summary>Accumulated plastic strain, never decreases.</summary>
        public float PlasticStrain;
        /// <summary>Signed permanent length change, m (negative = crushed).</summary>
        public float PlasticDelta;
        /// <summary>Energy this beam has absorbed by deforming permanently, J.</summary>
        public float PlasticWork;
        public bool Broken;
        /// <summary>
        /// Temporarily out of action without being damaged (a released door latch). The solver skips it;
        /// it does not count as broken and can be engaged again.
        /// </summary>
        public bool Inactive;
        public BeamKind Kind;
        /// <summary>Owning part, or -1 when the beam joins two different parts (an attachment).</summary>
        public int Part;
    }

    /// <summary>Parameter set used when adding beams. Copied into each beam.</summary>
    public struct BeamMaterial
    {
        public float K, C, YieldT, YieldC, Hardening, BreakStrainT, BreakStrainC, BreakForce, MinRatio;

        /// <summary>Ductile metal: yields symmetrically, tears after <paramref name="breakStrain"/> of permanent stretch.</summary>
        public static BeamMaterial Ductile(float k, float c, float yield, float breakStrain = 0.6f)
        {
            BeamMaterial m;
            m.K = k; m.C = c; m.YieldT = yield; m.YieldC = yield;
            m.Hardening = 0f;
            m.BreakStrainT = breakStrain;
            m.BreakStrainC = float.PositiveInfinity;
            m.BreakForce = float.PositiveInfinity;
            m.MinRatio = 0.25f;
            return m;
        }

        /// <summary>Brittle fastener: stays elastic, then snaps at <paramref name="breakForce"/>.</summary>
        public static BeamMaterial Fastener(float k, float c, float breakForce)
        {
            BeamMaterial m;
            m.K = k; m.C = c; m.YieldT = float.PositiveInfinity; m.YieldC = float.PositiveInfinity;
            m.Hardening = 0f;
            m.BreakStrainT = float.PositiveInfinity;
            m.BreakStrainC = float.PositiveInfinity;
            m.BreakForce = breakForce;
            m.MinRatio = 0.25f;
            return m;
        }
    }

    public struct BeamBreakEvent
    {
        public int Body;
        public int Beam;
        /// <summary>Owning part, or -1 for an attachment between two parts.</summary>
        public int Part;
        public double Time;
    }

    /// <summary>Damage bookkeeping of one named part (hood, bumper, frame rail ...).</summary>
    public sealed class PartInfo
    {
        public string Name;
        /// <summary>Beams fully inside the part.</summary>
        public int InternalBeams, InternalBroken;
        /// <summary>Beams joining this part to another one.</summary>
        public int AttachmentBeams, AttachmentBroken;
        /// <summary>Energy absorbed by permanent deformation of the part, J.</summary>
        public double PlasticWork;
        /// <summary>A small loose piece (a door mirror): once off, it still meets the ground, walls and other cars, but is not
        /// tested against the rest of its own car - that test is the costly one, and a mirror is not worth it.</summary>
        public bool NoSelfContact;

        /// <summary>The part had mounts and every one of them has failed. Its nodes keep being simulated.</summary>
        public bool Detached { get { return AttachmentBeams > 0 && AttachmentBroken == AttachmentBeams; } }
    }
}
