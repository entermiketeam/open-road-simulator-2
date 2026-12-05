using System;
using System.Collections.Generic;
using CrashSim.SoftBodyPhysics;
using CrashSim.Vehicles;

namespace CrashSim.Gameplay
{
    /// <summary>Open water: it drags on everything that goes in and partly carries it.</summary>
    public sealed class WaterForces : IForceGenerator
    {
        public void Apply(World world, float h)
        {
            float level = world.WaterLevel;
            if (float.IsNegativeInfinity(level)) return;
            foreach (SoftBody b in world.Bodies)
            {
                Vec3 min, max;
                b.Bounds(out min, out max);
                if (min.Y > level) continue;
                for (int i = 0; i < b.NodeCount; i++)
                {
                    float depth = level - b.Pos[i].Y;
                    if (depth <= 0f) continue;
                    // drag grows with speed; buoyancy takes most of the weight off, so the car sinks slowly
                    Vec3 v = b.Vel[i];
                    b.Force[i] = b.Force[i] - v * (b.Mass[i] * (2.5f + 0.6f * v.Length)) + new Vec3(0f, b.Mass[i] * 9.81f * MathF.Min(0.8f, depth * 1.5f), 0f);
                }
            }
        }
    }

    public static class WorldSetup
    {
        /// <summary>An empty world on a map: terrain, obstacles, water.</summary>
        public static World Create(MapData map, int solverHz)
        {
            World w = new World { SolverHz = solverHz };
            map.AddColliders(w);
            if (!float.IsNegativeInfinity(map.WaterLevel)) w.Forces.Add(new WaterForces());
            return w;
        }

        /// <summary>Stands a freshly built car on the map at (x, z), heading <paramref name="yaw"/> (0 = +z).</summary>
        public static void Place(Vehicle v, MapData map, float x, float z, float yaw)
        {
            Vec3 origin, right, up, fwd;
            TrafficSystem.PoseOn(map, x, z, new Vec3(MathF.Sin(yaw), 0f, MathF.Cos(yaw)), out origin, out right, out up, out fwd);
            v.Place(origin, right, up, fwd);
        }

        /// <summary>The map with this id, or null for the flat test ground.</summary>
        public static MapData Map(string id)
        {
            if (id == "island") return IslandMap.Get();
            if (id == "japan") return JapanMap.Get();
            if (id == "japan_night") return JapanMap.GetNight();
            if (id == "russia") return RussiaMap.Get();
            if (Array.IndexOf(OvalTrack.Ids, id) >= 0) return OvalTrack.Get(id);
            return null;
        }

        /// <summary>A patrol car in the local force's colours: black and white (US style), white over black in Japan, white with a blue stripe in Russia.</summary>
        public static VehicleSpec PoliceSpec(string region)
        {
            VehicleSpec s = VehicleFactory.Find("police").Clone();
            if (region == "jp") { s.Livery = "police_jp"; s.Color = new[] { 0.02f, 0.022f, 0.026f }; }
            else if (region == "ru") { s.Livery = "police_ru"; s.Color = new[] { 0.9f, 0.91f, 0.92f }; }
            return s;
        }

        /// <summary>A plausible mix of everyday cars for traffic, in assorted colours.</summary>
        public static VehicleSpec TrafficSpec(int index) { return TrafficSpec(index, null); }

        /// <summary>A traffic car for the map's region: the Japanese streets are mostly home-market saloons, coupes and wagons.</summary>
        public static VehicleSpec TrafficSpec(int index, string region)
        {
            string[] ids = region == "jp"
                ? new[] { "jdm_sedan", "hatchback", "jdm_wagon", "jdm_sedan", "jdm_coupe", "hatchback", "jdm_wagon", "sedan" }
                : new[] { "sedan", "hatchback", "wagon", "pickup", "hatchback", "sedan", "coupe", "wagon" };
            float[][] colours =
            {
                new[] { 0.8f, 0.8f, 0.82f }, new[] { 0.6f, 0.08f, 0.08f }, new[] { 0.1f, 0.25f, 0.5f }, new[] { 0.9f, 0.88f, 0.8f }, new[] { 0.12f, 0.12f, 0.13f },
                new[] { 0.85f, 0.7f, 0.15f }, new[] { 0.2f, 0.45f, 0.3f }, new[] { 0.55f, 0.57f, 0.6f }, new[] { 0.75f, 0.35f, 0.1f }, new[] { 0.3f, 0.5f, 0.7f },
            };
            VehicleSpec s = VehicleFactory.Find(ids[index % ids.Length]).Clone();
            s.Color = colours[(index * 3 + 1) % colours.Length];
            return s;
        }
    }
}
