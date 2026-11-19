using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace WarehouseMetrics
{
    public static class SampleMetricsLogGenerator
    {
        public const string RunId = "sample_seed0_nearest";
        public const int Seed = 0;
        public const string Allocator = "nearest";
        public const string Planner = "cooperative_astar";
        public const int FleetSize = 10;

        private sealed class SampleEvent
        {
            public int Tick;
            public string RobotId;
            public string TaskId;
            public string EventType;
            public int CellX;
            public int CellY;
            public string Detail;

            public SampleEvent(
                int tick,
                string robotId,
                string taskId,
                string eventType,
                int cellX,
                int cellY,
                string detail)
            {
                Tick = tick;
                RobotId = robotId;
                TaskId = taskId;
                EventType = eventType;
                CellX = cellX;
                CellY = cellY;
                Detail = detail;
            }
        }

        private static readonly SampleEvent[] Events =
        {
            new SampleEvent(0, "", "t0", "task_arrived", 4, 6, "pickup bin"),
            new SampleEvent(0, "", "t1", "task_arrived", 18, 9, "pickup bin"),
            new SampleEvent(1, "r0", "t0", "task_assigned", 2, 2, "nearest robot"),
            new SampleEvent(1, "r3", "t1", "task_assigned", 12, 8, "nearest robot"),
            new SampleEvent(1, "r1", "", "idle", 7, 14, "no task"),
            new SampleEvent(2, "r0", "t0", "move", 3, 2, ""),
            new SampleEvent(2, "r3", "t1", "move", 13, 8, ""),
            new SampleEvent(3, "r0", "t0", "move", 4, 2, ""),
            new SampleEvent(3, "r3", "t1", "move", 14, 8, ""),
            new SampleEvent(4, "r0", "t0", "move", 4, 3, ""),
            new SampleEvent(4, "r3", "t1", "move", 15, 8, ""),
            new SampleEvent(4, "r3", "t1", "conflict", 15, 8, "reservation overlap with r7"),
            new SampleEvent(5, "r0", "t0", "move", 4, 4, ""),
            new SampleEvent(5, "r3", "t1", "replan", 15, 8, "avoid reserved cell"),
            new SampleEvent(6, "r0", "t0", "move", 4, 5, ""),
            new SampleEvent(6, "r3", "t1", "move", 15, 9, ""),
            new SampleEvent(7, "r0", "t0", "move", 4, 6, ""),
            new SampleEvent(7, "r3", "t1", "move", 16, 9, ""),
            new SampleEvent(8, "r0", "t0", "pickup_start", 4, 6, "dwell 2"),
            new SampleEvent(8, "r3", "t1", "move", 17, 9, ""),
            new SampleEvent(9, "r0", "t0", "pickup_complete", 4, 6, ""),
            new SampleEvent(9, "r3", "t1", "move", 18, 9, ""),
            new SampleEvent(10, "r0", "t0", "move", 5, 6, "toward packing"),
            new SampleEvent(10, "r3", "t1", "pickup_start", 18, 9, "dwell 2"),
            new SampleEvent(11, "r0", "t0", "move", 6, 6, ""),
            new SampleEvent(11, "r3", "t1", "pickup_complete", 18, 9, ""),
            new SampleEvent(12, "r0", "t0", "move", 7, 6, ""),
            new SampleEvent(12, "r3", "t1", "move", 18, 10, "toward packing"),
            new SampleEvent(13, "r0", "t0", "move", 8, 6, ""),
            new SampleEvent(14, "r0", "t0", "move", 9, 6, ""),
            new SampleEvent(15, "r0", "t0", "move", 10, 6, ""),
            new SampleEvent(16, "r0", "t0", "dropoff_start", 10, 6, "packing station"),
            new SampleEvent(17, "r0", "t0", "dropoff_complete", 10, 6, ""),
            new SampleEvent(17, "r0", "t0", "task_complete", 10, 6, "latency 17"),
            new SampleEvent(18, "r3", "t1", "move", 16, 12, ""),
            new SampleEvent(19, "r3", "t1", "move", 14, 14, ""),
            new SampleEvent(20, "r3", "t1", "move", 12, 16, ""),
            new SampleEvent(21, "r3", "t1", "dropoff_start", 12, 16, "packing station"),
            new SampleEvent(22, "r3", "t1", "dropoff_complete", 12, 16, ""),
            new SampleEvent(22, "r3", "t1", "task_complete", 12, 16, "latency 22"),
            new SampleEvent(23, "r0", "", "idle", 10, 6, "queue empty"),
            new SampleEvent(23, "r3", "", "idle", 12, 16, "queue empty")
        };

        public static string WriteSampleLog(string outputDirectory)
        {
            string outputPath = Path.Combine(outputDirectory, RunId + ".csv");
            var rows = new List<Dictionary<string, string>>(Events.Length);

            foreach (SampleEvent sampleEvent in Events)
            {
                rows.Add(new Dictionary<string, string>
                {
                    { "tick", sampleEvent.Tick.ToString(CultureInfo.InvariantCulture) },
                    { "robot_id", sampleEvent.RobotId },
                    { "task_id", sampleEvent.TaskId },
                    { "event_type", sampleEvent.EventType },
                    { "cell_x", sampleEvent.CellX.ToString(CultureInfo.InvariantCulture) },
                    { "cell_y", sampleEvent.CellY.ToString(CultureInfo.InvariantCulture) },
                    { "run_id", RunId },
                    { "seed", Seed.ToString(CultureInfo.InvariantCulture) },
                    { "allocator", Allocator },
                    { "planner", Planner },
                    { "fleet_size", FleetSize.ToString(CultureInfo.InvariantCulture) },
                    { "detail", sampleEvent.Detail }
                });
            }

            MetricsCsvProcessor.WriteCsv(outputPath, rows);
            return outputPath;
        }
    }
}
