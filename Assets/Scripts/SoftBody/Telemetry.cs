using System.IO;
using System.Text;

namespace CrashSim.SoftBodyPhysics
{
    /// <summary>
    /// Streams a test run as JSON lines, schema "crashsim.telemetry/1" (read by tools/ctsd):
    ///   {"type":"header", ...}   once
    ///   {"type":"frame", ...}    one per sample, per body
    ///   {"type":"break", ...}    one per ruptured beam
    ///   {"type":"summary", ...}  once, with the per-part damage table
    /// The game works without it; it only writes local files.
    /// </summary>
    public sealed class TelemetryWriter
    {
        readonly TextWriter _w;
        readonly StringBuilder _sb = new StringBuilder(512);
        int _breaksWritten;

        public TelemetryWriter(TextWriter writer) { _w = writer; }

        public void Header(string test, World world, double speed, double angleDeg)
        {
            _sb.Length = 0;
            _sb.Append("{\"type\":\"header\",\"schema\":\"crashsim.telemetry/1\",\"test\":").Append(MiniJson.Quote(test))
               .Append(",\"solverHz\":").Append(world.SolverHz)
               .Append(",\"speed\":").Append(MiniJson.Num(speed))
               .Append(",\"angleDeg\":").Append(MiniJson.Num(angleDeg))
               .Append(",\"bodies\":[");
            for (int i = 0; i < world.Bodies.Count; i++)
            {
                SoftBody b = world.Bodies[i];
                if (i > 0) _sb.Append(',');
                _sb.Append("{\"name\":").Append(MiniJson.Quote(b.Name))
                   .Append(",\"mass\":").Append(MiniJson.Num(b.TotalMass))
                   .Append(",\"nodes\":").Append(b.NodeCount)
                   .Append(",\"beams\":").Append(b.BeamCount).Append('}');
            }
            _sb.Append("]}\n");
            _w.Write(_sb.ToString());
        }

        /// <param name="obstacleForce">Mean normal force on static obstacles (ground excluded) over the sample interval, N.</param>
        /// <param name="bodyForce">Mean normal force exchanged between soft bodies over the sample interval, N.</param>
        public void Frame(World world, double obstacleForce, double bodyForce)
        {
            for (int i = 0; i < world.Bodies.Count; i++)
            {
                SoftBody b = world.Bodies[i];
                Vec3 com = b.CenterOfMass, v = b.MeanVelocity, min, max;
                b.Bounds(out min, out max);
                _sb.Length = 0;
                _sb.Append("{\"type\":\"frame\",\"t\":").Append(MiniJson.Num(world.Time))
                   .Append(",\"body\":").Append(i)
                   .Append(",\"pos\":[").Append(MiniJson.Num(com.X)).Append(',').Append(MiniJson.Num(com.Y)).Append(',').Append(MiniJson.Num(com.Z))
                   .Append("],\"vel\":[").Append(MiniJson.Num(v.X)).Append(',').Append(MiniJson.Num(v.Y)).Append(',').Append(MiniJson.Num(v.Z))
                   .Append("],\"size\":[").Append(MiniJson.Num(max.X - min.X)).Append(',').Append(MiniJson.Num(max.Y - min.Y)).Append(',').Append(MiniJson.Num(max.Z - min.Z))
                   .Append("],\"ke\":").Append(MiniJson.Num(b.KineticEnergy))
                   .Append(",\"broken\":").Append(b.BrokenBeamCount)
                   .Append(",\"obstacleForce\":").Append(MiniJson.Num(obstacleForce))
                   .Append(",\"bodyForce\":").Append(MiniJson.Num(bodyForce))
                   .Append(",\"plastic\":").Append(MiniJson.Num(world.Energy.Plastic))
                   .Append(",\"damping\":").Append(MiniJson.Num(world.Energy.Damping))
                   .Append(",\"contact\":").Append(MiniJson.Num(world.Energy.Contact))
                   .Append(",\"rupture\":").Append(MiniJson.Num(world.Energy.Rupture))
                   .Append("}\n");
                _w.Write(_sb.ToString());
            }
            for (; _breaksWritten < world.BreakEvents.Count; _breaksWritten++)
            {
                BeamBreakEvent e = world.BreakEvents[_breaksWritten];
                SoftBody b = world.Bodies[e.Body];
                _sb.Length = 0;
                _sb.Append("{\"type\":\"break\",\"t\":").Append(MiniJson.Num(e.Time))
                   .Append(",\"body\":").Append(e.Body)
                   .Append(",\"beam\":").Append(e.Beam)
                   .Append(",\"part\":").Append(MiniJson.Quote(e.Part >= 0 ? b.Parts[e.Part].Name : "(attachment)"))
                   .Append("}\n");
                _w.Write(_sb.ToString());
            }
        }

        public void Summary(World world, double startEnergy)
        {
            _sb.Length = 0;
            _sb.Append("{\"type\":\"summary\",\"t\":").Append(MiniJson.Num(world.Time))
               .Append(",\"startEnergy\":").Append(MiniJson.Num(startEnergy))
               .Append(",\"endEnergy\":").Append(MiniJson.Num(world.MechanicalEnergy()))
               .Append(",\"plastic\":").Append(MiniJson.Num(world.Energy.Plastic))
               .Append(",\"damping\":").Append(MiniJson.Num(world.Energy.Damping))
               .Append(",\"contact\":").Append(MiniJson.Num(world.Energy.Contact))
               .Append(",\"rupture\":").Append(MiniJson.Num(world.Energy.Rupture))
               .Append(",\"external\":").Append(MiniJson.Num(world.Energy.External))
               .Append(",\"parts\":[");
            bool first = true;
            for (int i = 0; i < world.Bodies.Count; i++)
            {
                SoftBody b = world.Bodies[i];
                for (int p = 0; p < b.Parts.Count; p++)
                {
                    PartInfo part = b.Parts[p];
                    if (!first) _sb.Append(',');
                    first = false;
                    _sb.Append("{\"body\":").Append(i)
                       .Append(",\"name\":").Append(MiniJson.Quote(part.Name))
                       .Append(",\"detached\":").Append(part.Detached ? "true" : "false")
                       .Append(",\"attachments\":").Append(part.AttachmentBeams)
                       .Append(",\"attachmentsBroken\":").Append(part.AttachmentBroken)
                       .Append(",\"beams\":").Append(part.InternalBeams)
                       .Append(",\"beamsBroken\":").Append(part.InternalBroken)
                       .Append(",\"plasticJ\":").Append(MiniJson.Num(part.PlasticWork)).Append('}');
                }
            }
            _sb.Append("]}\n");
            _w.Write(_sb.ToString());
        }
    }
}
