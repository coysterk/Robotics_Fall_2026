using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Pathfinding;
using UnityEngine;

// Anthony's allocation layer. Drop this on an empty object in Demo and press Play.
// It drives the existing AIPath agent (and optional clones) and writes the metrics CSV.
// SampleAgent is left on the robot but disabled while this coordinator is running,
// so the two scripts do not fight over the destination.
[DefaultExecutionOrder(-50)]
public class FleetCoordinator : MonoBehaviour
{
    public enum AllocatorMode
    {
        Nearest,
        Random,
        QLearning,
        Auction
    }

    [Header("Run")]
    public AllocatorMode mode = AllocatorMode.Nearest;
    public int seed = 0;
    [Tooltip("Includes the robot already in the scene.")]
    public int fleetSize = 4;
    public float tickSeconds = 0.5f;
    public float cellSize = 1f;

    [Header("Tasks")]
    [Tooltip("Used only when the scene has no DeliveryTask markers.")]
    public int generatedTaskCount = 6;
    public float arrivalRadius = 1.5f;
    public float conflictRadius = 1.25f;
    [Tooltip("Ticks a robot may hold one task before it is given up as stuck.")]
    public int taskTimeoutTicks = 160;

    [Header("Q-learning")]
    [Tooltip("Load the saved table and stop exploring. Use this for the E4 comparison pass.")]
    public bool evaluateOnly;

    readonly List<RobotRuntime> robots = new List<RobotRuntime>();
    readonly List<DeliveryTask> tasks = new List<DeliveryTask>();
    readonly HashSet<string> overlappingPairs = new HashSet<string>();

    ITaskAllocator allocator;
    MetricsRunLogger logger;
    float accumulator;
    int tick;
    int conflictEvents;
    bool finished;
    bool booted;

    class RobotRuntime
    {
        public string id;
        public IAstarAI ai;
        public Transform transform;
        public DeliveryTask task;
        public int assignTick;
        public int stateId;
        public int action;
        public bool hasLearning;
        public float pathLength;
        public int idleTicks;
        public bool idleOpen;
        public int conflictsDuringTask;
        public int cellX = int.MinValue;
        public int cellY = int.MinValue;
        public float workload;
        public int tasksCompleted;
        public int tasksFailed;
        public int busyTicks;
    }

    IEnumerator Start()
    {
        Random.InitState(seed);
        // Let LevelGenerator.Start() build the level and rescan the A* graph first.
        yield return null;
        yield return null;
        Boot();
    }

    void Update()
    {
        if (!booted || finished) return;
        accumulator += Time.deltaTime;
        while (accumulator >= tickSeconds && !finished)
        {
            accumulator -= tickSeconds;
            Step();
        }
    }

    void OnDisable()
    {
        if (!booted) return;
        Finish(partial: !finished);
    }

    void Boot()
    {
        ComputeGridOrigin();

        AIPath[] paths = Object.FindObjectsByType<AIPath>(FindObjectsSortMode.None);
        if (paths.Length == 0)
        {
            Debug.LogError("FleetCoordinator: no AIPath robot in the scene.");
            enabled = false;
            return;
        }

        AIPath prototype = paths[0];
        for (int i = 0; i < paths.Length; i++)
        {
            if (paths[i].GetComponent<SampleAgent>() != null)
            {
                prototype = paths[i];
                break;
            }
        }

        int clones = Mathf.Max(0, fleetSize - paths.Length);

        // Edited by coy: spawn clones in a grid pattern (rows/columns) instead of a straight line.
        int gridColumns = Mathf.CeilToInt(Mathf.Sqrt(clones));
        for (int i = 0; i < clones; i++)
        {
            // Edited by coy: compute row/column from index so robots fan out in a grid from the prototype.
            int column = gridColumns > 0 ? i % gridColumns : 0;
            int row = gridColumns > 0 ? i / gridColumns : 0;
            Vector3 offset = new Vector3(2.5f * (column + 1), 0f, 2.5f * row);
            GameObject clone = Object.Instantiate(prototype.gameObject, prototype.transform.position + offset, prototype.transform.rotation);
            clone.name = prototype.name + "_r" + (paths.Length + i);
        }

        paths = Object.FindObjectsByType<AIPath>(FindObjectsSortMode.None);
        System.Array.Sort(paths, delegate(AIPath left, AIPath right)
        {
            return string.CompareOrdinal(left.name, right.name);
        });

        for (int i = 0; i < paths.Length; i++)
        {
            SampleAgent sample = paths[i].GetComponent<SampleAgent>();
            if (sample != null) sample.enabled = false;

            IAstarAI ai = paths[i].GetComponent<IAstarAI>();
            if (ai == null) continue;
            ai.isStopped = true;
            ai.destination = paths[i].transform.position;

            robots.Add(new RobotRuntime
            {
                id = "r" + i,
                ai = ai,
                transform = paths[i].transform
            });
        }

        CollectOrCreateTasks(prototype.transform.position);
        allocator = CreateAllocator();

        logger = gameObject.GetComponent<MetricsRunLogger>();
        if (logger == null) logger = gameObject.AddComponent<MetricsRunLogger>();
        logger.seed = seed;
        logger.allocator = allocator.Name;
        logger.planner = "astar_aipath";
        logger.fleetSize = robots.Count;
        logger.runId = NextRunId(allocator.Name, seed);

        for (int i = 0; i < tasks.Count; i++)
        {
            tasks[i].taskId = "t" + i;
            tasks[i].arriveTick = 0;
            LogTask(tasks[i], "", "task_arrived", "pickup");
        }

        booted = true;
        Debug.Log("FleetCoordinator " + allocator.Name + " seed " + seed + " robots " + robots.Count + " tasks " + tasks.Count + " run " + logger.runId);
    }

    void Step()
    {
        tick++;
        CompleteArrivals();
        AssignFreeRobots();
        TrackMotion();
        TrackConflicts();

        bool allDone = tasks.Count > 0;
        for (int i = 0; i < tasks.Count; i++)
        {
            if (!tasks[i].completed && !tasks[i].failed) allDone = false;
        }
        if (allDone) Finish(partial: false);
    }

    void TrackMotion()
    {
        for (int i = 0; i < robots.Count; i++)
        {
            RobotRuntime robot = robots[i];
            Vector3 position = robot.transform.position;
            if (lastPositions.ContainsKey(robot.id))
            {
                robot.pathLength += AllocationMath.FlatDistance(position, LastPosition(robot));
            }
            RememberPosition(robot, position);

            int cellX = Cell(position.x);
            int cellY = Cell(position.z);
            bool moved = cellX != robot.cellX || cellY != robot.cellY;
            robot.cellX = cellX;
            robot.cellY = cellY;

            if (robot.task == null)
            {
                robot.idleTicks++;
                if (robot.idleOpen) continue;
                robot.idleOpen = true;
                logger.Log(tick, robot.id, "", "idle", cellX, cellY, "no task");
                continue;
            }

            robot.idleOpen = false;
            if (!moved) continue;
            logger.Log(tick, robot.id, robot.task.taskId, "move", cellX, cellY, "");
        }
    }

    void TrackConflicts()
    {
        var now = new HashSet<string>();
        for (int i = 0; i < robots.Count; i++)
        {
            for (int j = i + 1; j < robots.Count; j++)
            {
                float distance = AllocationMath.FlatDistance(robots[i].transform.position, robots[j].transform.position);
                if (distance > conflictRadius) continue;
                string pair = robots[i].id + "|" + robots[j].id;
                now.Add(pair);
                conflictEvents++;
                if (robots[i].task != null) robots[i].conflictsDuringTask++;
                if (robots[j].task != null) robots[j].conflictsDuringTask++;
                if (overlappingPairs.Contains(pair)) continue;

                RobotRuntime owner = robots[i].task != null ? robots[i] : robots[j];
                if (owner.task == null) continue;
                logger.Log(tick, owner.id, owner.task.taskId, "conflict", owner.cellX, owner.cellY, "overlap " + (owner == robots[i] ? robots[j].id : robots[i].id));
                logger.Log(tick, owner.id, owner.task.taskId, "replan", owner.cellX, owner.cellY, "dynamic obstacle or robot");
                owner.ai.SearchPath();
            }
        }
        overlappingPairs.Clear();
        foreach (string pair in now) overlappingPairs.Add(pair);
    }

    void CompleteArrivals()
    {
        for (int i = 0; i < robots.Count; i++)
        {
            RobotRuntime robot = robots[i];
            if (robot.task == null || robot.assignTick == tick) continue;
            robot.busyTicks++;

            float distance = AllocationMath.FlatDistance(robot.transform.position, robot.task.transform.position);
            bool near = distance <= arrivalRadius;
            bool arrived = near || (!robot.ai.pathPending && robot.ai.reachedEndOfPath && distance <= Mathf.Max(arrivalRadius, 3f));

            if (!arrived)
            {
                if (tick - robot.assignTick > taskTimeoutTicks)
                {
                    robot.task.failed = true;
                    robot.task.assigned = false;
                    robot.tasksFailed++;
                    logger.Log(tick, robot.id, robot.task.taskId, "task_failed", Cell(robot.transform.position.x), Cell(robot.transform.position.z), "timeout");
                    robot.task = null;
                    robot.hasLearning = false;
                    robot.conflictsDuringTask = 0;
                    robot.ai.isStopped = true;
                }
                continue;
            }

            robot.tasksCompleted++;
            DeliveryTask task = robot.task;
            task.completed = true;
            task.assigned = false;
            int latency = tick - task.arriveTick;
            latencyAccumulator += latency;
            if (tick > lastCompleteTick) lastCompleteTick = tick;
            logger.Log(tick, robot.id, task.taskId, "task_complete", Cell(task.transform.position.x), Cell(task.transform.position.z), "latency " + latency);

            if (robot.hasLearning)
            {
                float reward = 8f - 0.15f * (tick - robot.assignTick) - 2f * robot.conflictsDuringTask;
                int nextState = -1;
                int nextActions = 0;
                QLearningAllocator learner = allocator as QLearningAllocator;
                if (learner != null)
                {
                    List<TaskSnapshot> remaining = WaitingSnapshots();
                    nextActions = learner.ValidActionCount(remaining.Count);
                    nextState = learner.EncodeRemaining(Snapshot(robot, false), remaining, FleetSnapshots());
                }
                allocator.Observe(robot.stateId, robot.action, reward, nextState, nextActions);
            }

            robot.task = null;
            robot.conflictsDuringTask = 0;
            robot.hasLearning = false;
            robot.ai.isStopped = true;
        }
    }

    void AssignFreeRobots()
    {
        var waiting = new List<DeliveryTask>();
        for (int i = 0; i < tasks.Count; i++)
        {
            if (!tasks[i].completed && !tasks[i].assigned && !tasks[i].failed) waiting.Add(tasks[i]);
        }
        if (waiting.Count == 0) return;

        var fleet = FleetSnapshots();
        for (int i = 0; i < robots.Count; i++)
        {
            RobotRuntime robot = robots[i];
            if (robot.task != null) continue;
            if (waiting.Count == 0) break;

            List<TaskSnapshot> snapshots = new List<TaskSnapshot>(waiting.Count);
            for (int t = 0; t < waiting.Count; t++)
            {
                snapshots.Add(new TaskSnapshot
                {
                    id = waiting[t].taskId,
                    position = waiting[t].transform.position,
                    priority = waiting[t].priority
                });
            }

            TaskDecision decision = allocator.Select(Snapshot(robot, false), snapshots, fleet);
            if (decision.waitingIndex < 0 || decision.waitingIndex >= waiting.Count) continue;

            DeliveryTask chosen = waiting[decision.waitingIndex];
            waiting.RemoveAt(decision.waitingIndex);
            chosen.assigned = true;
            robot.task = chosen;
            robot.assignTick = tick;
            robot.stateId = decision.stateId;
            robot.action = decision.action;
            robot.hasLearning = decision.hasLearning;
            robot.conflictsDuringTask = 0;
            robot.idleOpen = false;

            robot.ai.isStopped = false;
            robot.ai.destination = chosen.transform.position;
            robot.ai.SearchPath();
            robot.workload += AllocationMath.FlatDistance(robot.transform.position, chosen.transform.position);
            string detail = allocator.Name;
            if (allocator.Name == "auction")
            {
                detail = "bid=" + decision.bid.ToString("0.###", CultureInfo.InvariantCulture);
            }
            logger.Log(tick, robot.id, chosen.taskId, "task_assigned", Cell(robot.transform.position.x), Cell(robot.transform.position.z), detail);
        }
    }

    void Finish(bool partial)
    {
        if (logger == null || finished) return;
        finished = true;
        WriteSummary(partial);
        if (allocator != null) allocator.Save();
        logger.Flush();
        int completed = 0;
        for (int i = 0; i < tasks.Count; i++) if (tasks[i].completed) completed++;
        Debug.Log("FleetCoordinator finished partial=" + partial + " completed " + completed + "/" + tasks.Count + " at tick " + tick);
    }

    void WriteSummary(bool partial)
    {
        int completed = 0;
        for (int i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].completed) completed++;
        }

        int makespan = lastCompleteTick;

        int idle = 0;
        float path = 0f;
        for (int i = 0; i < robots.Count; i++)
        {
            idle += robots[i].idleTicks;
            path += robots[i].pathLength;
        }
        int slots = Mathf.Max(1, robots.Count * Mathf.Max(1, tick));
        float idleFraction = idle / (float)slots;
        float meanLatency = completed == 0 ? 0f : latencyAccumulator / (float)completed;

        string pathOut = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../MetricsLogs/run_summary.csv"));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(pathOut));
        bool writeHeader = !File.Exists(pathOut);
        using (var writer = new StreamWriter(pathOut, true, new UTF8Encoding(false)))
        {
            if (writeHeader)
            {
                writer.WriteLine("run_id,seed,allocator,planner,fleet_size,tasks_completed,tasks_total,makespan_ticks,mean_latency_ticks,idle_tick_fraction,total_path_length,conflict_count,partial");
            }
            writer.WriteLine(string.Join(",", new string[]
            {
                logger.runId,
                seed.ToString(CultureInfo.InvariantCulture),
                allocator.Name,
                "astar_aipath",
                robots.Count.ToString(CultureInfo.InvariantCulture),
                completed.ToString(CultureInfo.InvariantCulture),
                tasks.Count.ToString(CultureInfo.InvariantCulture),
                makespan.ToString(CultureInfo.InvariantCulture),
                meanLatency.ToString("0.###", CultureInfo.InvariantCulture),
                idleFraction.ToString("0.###", CultureInfo.InvariantCulture),
                path.ToString("0.###", CultureInfo.InvariantCulture),
                conflictEvents.ToString(CultureInfo.InvariantCulture),
                partial ? "1" : "0"
            }));
        }
        Debug.Log("Run summary appended -> " + pathOut);
    }

    void WriteRobotSummary()
    {
        string pathOut = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../MetricsLogs/robot_summary.csv"));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(pathOut));
        bool writeHeader = !File.Exists(pathOut);
        int totalTicks = Mathf.Max(1, tick);
        using (var writer = new StreamWriter(pathOut, true, new UTF8Encoding(false)))
        {
            if (writeHeader)
            {
                writer.WriteLine("run_id,robot_id,tasks_completed,tasks_failed,path_length,idle_ticks,busy_fraction,workload");
            }
            for (int i = 0; i < robots.Count; i++)
            {
                RobotRuntime r = robots[i];
                writer.WriteLine(string.Join(",", new string[]
                {
                    logger.runId,
                    r.id,
                    r.tasksCompleted.ToString(CultureInfo.InvariantCulture),
                    r.tasksFailed.ToString(CultureInfo.InvariantCulture),
                    r.pathLength.ToString("0.###", CultureInfo.InvariantCulture),
                    r.idleTicks.ToString(CultureInfo.InvariantCulture),
                    (r.busyTicks / (float)totalTicks).ToString("0.###", CultureInfo.InvariantCulture),
                    r.workload.ToString("0.###", CultureInfo.InvariantCulture)
                }));
            }
        }
    }

    int latencyAccumulator;
    int lastCompleteTick;

    void LogTask(DeliveryTask task, string robotId, string eventType, string detail)
    {
        logger.Log(tick, robotId, task.taskId, eventType, Cell(task.transform.position.x), Cell(task.transform.position.z), detail);
    }

    ITaskAllocator CreateAllocator()
    {
        if (mode == AllocatorMode.Random) return new RandomTaskAllocator(seed);
        if (mode == AllocatorMode.Auction) return new AuctionAllocator();
        if (mode == AllocatorMode.QLearning)
        {
            string tablePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../MetricsLogs/qlearning_qtable.csv"));
            return new QLearningAllocator(seed, tablePath, evaluateOnly);
        }
        return new NearestRobotAllocator();
    }

    void CollectOrCreateTasks(Vector3 robotPosition)
    {
        DeliveryTask[] existing = Object.FindObjectsByType<DeliveryTask>(FindObjectsSortMode.None);
        if (existing.Length > 0)
        {
            tasks.AddRange(existing);
            FlagUnreachableTasks(robotPosition);
            return;
        }

        Transform destination = null;
        GameObject destinationObject = GameObject.Find("destination");
        if (destinationObject != null) destination = destinationObject.transform;
        Vector3 end = destination != null ? destination.position : robotPosition + new Vector3(0f, 0f, 12f);
        end.y = robotPosition.y;

        var folder = new GameObject("GeneratedTasks");
        int count = Mathf.Max(1, generatedTaskCount);
        for (int i = 0; i < count; i++)
        {
            float u = (i + 1f) / (count + 1f);
            Vector3 point = Vector3.Lerp(robotPosition, end, u);
            point.x += (i % 2 == 0 ? 3f : -3f);
            point.y = robotPosition.y;
            var marker = new GameObject("task_" + i);
            marker.transform.SetParent(folder.transform, false);
            marker.transform.position = point;
            DeliveryTask created = marker.AddComponent<DeliveryTask>();
            created.priority = 3;
            tasks.Add(created);
        }
    }

    List<RobotSnapshot> FleetSnapshots()
    {
        var fleet = new List<RobotSnapshot>(robots.Count);
        for (int i = 0; i < robots.Count; i++) fleet.Add(Snapshot(robots[i], robots[i].task != null));
        return fleet;
    }

    List<TaskSnapshot> WaitingSnapshots()
    {
        var waiting = new List<TaskSnapshot>();
        for (int i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].completed || tasks[i].assigned || tasks[i].failed) continue;
            waiting.Add(new TaskSnapshot
            {
                id = tasks[i].taskId,
                position = tasks[i].transform.position,
                priority = tasks[i].priority
            });
        }
        return waiting;
    }

    RobotSnapshot Snapshot(RobotRuntime robot, bool busy)
    {
        return new RobotSnapshot
        {
            id = robot.id,
            position = robot.transform.position,
            busy = busy,
            workload = robot.workload
        };
    }

    // Grid origin = south-west corner of the generated floor, so cells are 0-based.
    float originX;
    float originZ;
    int maxCellX = int.MaxValue;
    int maxCellY = int.MaxValue;

    void ComputeGridOrigin()
    {
        LevelGenerator generator = Object.FindFirstObjectByType<LevelGenerator>();
        if (generator == null) return;

        originX = generator.center.x - generator.width * 0.5f;
        originZ = generator.center.z - generator.depth * 0.5f;
        float size = cellSize <= 0f ? 1f : cellSize;
        maxCellX = Mathf.Max(0, Mathf.CeilToInt(generator.width / size) - 1);
        maxCellY = Mathf.Max(0, Mathf.CeilToInt(generator.depth / size) - 1);
        Debug.Log("Grid origin (" + originX + ", " + originZ + ") cellSize " + cellSize + " maxCell (" + maxCellX + ", " + maxCellY + ")");
    }

    int CellX(float worldX)
    {
        float size = cellSize <= 0f ? 1f : cellSize;
        return Mathf.Clamp(Mathf.FloorToInt((worldX - originX) / size), 0, maxCellX);
    }

    int CellY(float worldZ)
    {
        float size = cellSize <= 0f ? 1f : cellSize;
        return Mathf.Clamp(Mathf.FloorToInt((worldZ - originZ) / size), 0, maxCellY);
    }
    int Cell(float world)
    {
        float size = cellSize <= 0f ? 1f : cellSize;
        return Mathf.RoundToInt(world / size);
    }

    readonly Dictionary<string, Vector3> lastPositions = new Dictionary<string, Vector3>();

    Vector3 LastPosition(RobotRuntime robot)
    {
        Vector3 position;
        if (lastPositions.TryGetValue(robot.id, out position)) return position;
        return robot.transform.position;
    }

    void RememberPosition(RobotRuntime robot, Vector3 position)
    {
        lastPositions[robot.id] = position;
    }

    string NextRunId(string allocatorName, int runSeed)
    {
        string summaryPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../MetricsLogs/run_summary.csv"));
        int trial = 0;
        string prefix = allocatorName + "_seed" + runSeed.ToString(CultureInfo.InvariantCulture) + "_t";
        if (File.Exists(summaryPath))
        {
            string[] lines = File.ReadAllLines(summaryPath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(prefix, System.StringComparison.Ordinal)) trial++;
            }
        }
        return prefix + trial.ToString(CultureInfo.InvariantCulture);
    }

    void FlagUnreachableTasks(Vector3 robotPosition)
    {
        if (AstarPath.active == null) return;

        GraphNode start = AstarPath.active.GetNearest(robotPosition, NearestNodeConstraint.Walkable).node;
        for (int i = 0; i < tasks.Count; i++)
        {
            GraphNode end = AstarPath.active.GetNearest(tasks[i].transform.position, NearestNodeConstraint.Walkable).node;
            if (start == null || end == null || !PathUtilities.IsPathPossible(start, end))
            {
                tasks[i].failed = true;
                Debug.LogWarning("FleetCoordinator: " + tasks[i].name + " is unreachable and was skipped.");
            }
        }
    }
}
