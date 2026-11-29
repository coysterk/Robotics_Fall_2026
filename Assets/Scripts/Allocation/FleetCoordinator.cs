using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Pathfinding;
using UnityEngine;
using Path = System.IO.Path;    // 11/28: resolves Path ambiguity between System.IO and Pathfinding

// Anthony's allocation layer. Drop this on an empty object in Demo and press Play.
// It drives the existing AIPath agent (and optional clones) and writes the metrics CSV.
// SampleAgent is left on the robot but disabled while this coordinator is running,
// so the two scripts do not fight over the destination.
// 11/28: Robert's edits
[DefaultExecutionOrder(-50)]
public class FleetCoordinator : MonoBehaviour
{
    public enum AllocatorMode
    {
        Nearest,
        Random,
        QLearning,
        Auction    // 11/28: Without an Auction entry, you cannot select the mode in the inspector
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
    }

    void Start()
    {
        Random.InitState(seed);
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
        for (int i = 0; i < clones; i++)
        {
            Vector3 offset = new Vector3(2.5f * (i + 1), 0f, 0f);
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
        AssignFreeRobots();
        TrackMotion();
        TrackConflicts();
        CompleteArrivals();

        bool allDone = tasks.Count > 0;
        for (int i = 0; i < tasks.Count; i++)
        {
            if (!tasks[i].completed) allDone = false;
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
            if (robot.ai.pathPending || !robot.ai.reachedEndOfPath) continue;
            float distance = AllocationMath.FlatDistance(robot.transform.position, robot.task.transform.position);
            if (distance > Mathf.Max(arrivalRadius, 3f)) continue;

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
            workloadOf[robot.id] = 0;    // 11/28: task completed, so the robot's open-task count returns to zero; keeps the workload penalty accurate across the episode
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
            if (!tasks[i].completed && !tasks[i].assigned) waiting.Add(tasks[i]);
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
                snapshots.Add(new TaskSnapshot { id = waiting[t].taskId, position = waiting[t].transform.position, priority = 3 });    // 11/28: added priority
            }

            TaskDecision decision = allocator.Select(Snapshot(robot, false), snapshots, fleet);
            if (decision.waitingIndex < 0 || decision.waitingIndex >= waiting.Count) continue;

            DeliveryTask chosen = waiting[decision.waitingIndex];
            waiting.RemoveAt(decision.waitingIndex);
            chosen.assigned = true;
            robot.task = chosen;
            workloadOf[robot.id] = (workloadOf.TryGetValue(robot.id, out int w) ? w : 0) + 1;    // 11/28: per-robot open-task count; feeds the +3*workload penalty in the auction bid (design doc default W=3)
            robot.assignTick = tick;
            robot.stateId = decision.stateId;
            robot.action = decision.action;
            robot.hasLearning = decision.hasLearning;
            robot.conflictsDuringTask = 0;
            robot.idleOpen = false;

            robot.ai.isStopped = false;
            robot.ai.destination = chosen.transform.position;
            robot.ai.SearchPath();
            logger.Log(tick, robot.id, chosen.taskId, "task_assigned", Cell(robot.transform.position.x), Cell(robot.transform.position.z),
                allocator.Name + (allocator.Name == "auction" ? " bid " + decision.bid.ToString("F2", CultureInfo.InvariantCulture) : ""));    // 11/28: ensures that only auction assignments log a bid, regardless of its value 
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

        string pathOut = Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/run_summary.csv"));
        Directory.CreateDirectory(Path.GetDirectoryName(pathOut));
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

    int latencyAccumulator;
    int lastCompleteTick;
    readonly Dictionary<string, int> workloadOf = new Dictionary<string, int>();   // 11/28: per-robot open-task count for the auction bid

    void LogTask(DeliveryTask task, string robotId, string eventType, string detail)
    {
        logger.Log(tick, robotId, task.taskId, eventType, Cell(task.transform.position.x), Cell(task.transform.position.z), detail);
    }

    ITaskAllocator CreateAllocator()
    {
        if (mode == AllocatorMode.Random) return new RandomTaskAllocator(seed);
        if (mode == AllocatorMode.QLearning)
        {
            string tablePath = Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/qlearning_qtable.csv"));
            return new QLearningAllocator(seed, tablePath, evaluateOnly);
        }
        if (mode == AllocatorMode.Auction) return new AuctionAllocator();   // 11/28: added
        return new NearestRobotAllocator();
    }

    void CollectOrCreateTasks(Vector3 robotPosition)
    {
        DeliveryTask[] existing = Object.FindObjectsByType<DeliveryTask>(FindObjectsSortMode.None);
        if (existing.Length > 0)
        {
            tasks.AddRange(existing);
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
            tasks.Add(marker.AddComponent<DeliveryTask>());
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
            if (tasks[i].completed || tasks[i].assigned) continue;
            waiting.Add(new TaskSnapshot { id = tasks[i].taskId, position = tasks[i].transform.position, priority = 3 });    // 11/28: added priority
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
            workload = workloadOf.TryGetValue(robot.id, out int w) ? w : 0    // 11/28: returns 0 for any robot with no dictionary entry
        };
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
        string summaryPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../MetricsLogs/run_summary.csv"));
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
}
