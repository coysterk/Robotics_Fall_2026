using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public struct RobotSnapshot
{
    public string id;
    public Vector3 position;
    public bool busy;
    public float workload;      // 11/28: Robert added the field the bid formula reads
}

public struct TaskSnapshot
{
    public string id;
    public Vector3 position;
    public int priority;        // 11/28: added the field the bid formula reads. 1 = highest, 3 = lowest (canonical, per design doc)
}

public struct TaskDecision
{
    public int waitingIndex;
    public int stateId;
    public int action;
    public bool hasLearning;
    public float bid;           // 11/28: Robert added winning bid value, for the task_assigned log detail
}

public interface ITaskAllocator
{
    string Name { get; }

    TaskDecision Select(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet);

    void Observe(int stateId, int action, float reward, int nextStateId, int nextValidActions);

    void Save();
}

public static class AllocationMath
{
    public static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}

// Each free robot takes the closest waiting task. Deterministic given positions.
public sealed class NearestRobotAllocator : ITaskAllocator
{
    public string Name { get { return "nearest"; } }

    public TaskDecision Select(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet)
    {
        int best = 0;
        float bestDistance = AllocationMath.FlatDistance(robot.position, waiting[0].position);
        for (int i = 1; i < waiting.Count; i++)
        {
            float distance = AllocationMath.FlatDistance(robot.position, waiting[i].position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return new TaskDecision { waitingIndex = best, stateId = -1, action = -1, hasLearning = false };
    }

    public void Observe(int stateId, int action, float reward, int nextStateId, int nextValidActions) { }

    public void Save() { }
}

// Each free robot takes a uniform random waiting task. Seeded so a run repeats.
public sealed class RandomTaskAllocator : ITaskAllocator
{
    readonly System.Random random;

    public RandomTaskAllocator(int seed)
    {
        random = new System.Random(seed);
    }

    public string Name { get { return "random"; } }

    public TaskDecision Select(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet)
    {
        return new TaskDecision
        {
            waitingIndex = random.Next(waiting.Count),
            stateId = -1,
            action = -1,
            hasLearning = false
        };
    }

    public void Observe(int stateId, int action, float reward, int nextStateId, int nextValidActions) { }

    public void Save() { }
}

// Tabular Q-learning over a 3-feature state and up to 4 nearest-task slots.
// State: distance bin to the nearest task, queue-depth bin, congestion bin at that task.
// Action: which of the 4 nearest waiting tasks this free robot takes.
// Reward is applied when the task completes, not when it is assigned.
public sealed class QLearningAllocator : ITaskAllocator
{
    public const int MaxActions = 4;
    const int DistanceBins = 3;
    const int QueueBins = 3;
    const int CongestionBins = 3;
    const int StateCount = DistanceBins * QueueBins * CongestionBins;

    readonly float[,] q = new float[StateCount, MaxActions];
    readonly System.Random random;
    readonly string tablePath;

    float epsilon;
    readonly float epsilonMin;
    readonly float epsilonDecay;
    readonly float alpha;
    readonly float gamma;
    readonly bool evaluateOnly;

    public QLearningAllocator(int seed, string tablePath, bool evaluateOnly)
    {
        this.tablePath = tablePath;
        this.evaluateOnly = evaluateOnly;
        random = new System.Random(seed);
        epsilon = evaluateOnly ? 0f : 0.30f;
        epsilonMin = 0.05f;
        epsilonDecay = 0.995f;
        alpha = 0.15f;
        gamma = 0.90f;
        Load();
    }

    public string Name { get { return "qlearning"; } }

    public TaskDecision Select(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet)
    {
        List<int> nearest = NearestIndices(robot, waiting);
        int valid = nearest.Count;
        int stateId = Encode(robot, waiting, fleet, nearest);

        int action;
        if (!evaluateOnly && random.NextDouble() < epsilon)
        {
            action = random.Next(valid);
        }
        else
        {
            action = ArgMax(stateId, valid);
        }

        return new TaskDecision
        {
            waitingIndex = nearest[action],
            stateId = stateId,
            action = action,
            hasLearning = true
        };
    }

    public void Observe(int stateId, int action, float reward, int nextStateId, int nextValidActions)
    {
        if (evaluateOnly || stateId < 0 || action < 0) return;

        float nextMax = 0f;
        if (nextStateId >= 0 && nextValidActions > 0)
        {
            nextMax = q[nextStateId, ArgMax(nextStateId, Mathf.Min(nextValidActions, MaxActions))];
        }

        float target = reward + gamma * nextMax;
        q[stateId, action] += alpha * (target - q[stateId, action]);

        if (epsilon > epsilonMin)
        {
            epsilon = Mathf.Max(epsilonMin, epsilon * epsilonDecay);
        }
    }

    public int EncodeRemaining(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet)
    {
        if (waiting.Count == 0) return -1;
        return Encode(robot, waiting, fleet, NearestIndices(robot, waiting));
    }

    public int ValidActionCount(int waitingCount)
    {
        if (waitingCount <= 0) return 0;
        return Mathf.Min(waitingCount, MaxActions);
    }

    public void Save()
    {
        if (string.IsNullOrEmpty(tablePath)) return;
        string directory = Path.GetDirectoryName(tablePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        using (var writer = new StreamWriter(tablePath, false))
        {
            writer.WriteLine("state,action,q,epsilon");
            for (int state = 0; state < StateCount; state++)
            {
                for (int action = 0; action < MaxActions; action++)
                {
                    writer.Write(state.ToString(CultureInfo.InvariantCulture));
                    writer.Write(',');
                    writer.Write(action.ToString(CultureInfo.InvariantCulture));
                    writer.Write(',');
                    writer.Write(q[state, action].ToString("R", CultureInfo.InvariantCulture));
                    writer.Write(',');
                    writer.WriteLine(epsilon.ToString("R", CultureInfo.InvariantCulture));
                }
            }
        }
    }

    void Load()
    {
        if (string.IsNullOrEmpty(tablePath) || !File.Exists(tablePath)) return;
        string[] lines = File.ReadAllLines(tablePath);
        for (int i = 1; i < lines.Length; i++)
        {
            string[] parts = lines[i].Split(',');
            if (parts.Length < 3) continue;
            int state;
            int action;
            float value;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out state)) continue;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out action)) continue;
            if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) continue;
            if (state < 0 || state >= StateCount || action < 0 || action >= MaxActions) continue;
            q[state, action] = value;
            if (parts.Length > 3)
            {
                float storedEpsilon;
                if (float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out storedEpsilon))
                {
                    epsilon = evaluateOnly ? 0f : storedEpsilon;
                }
            }
        }
    }

    int Encode(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet, List<int> nearest)
    {
        float nearestDistance = AllocationMath.FlatDistance(robot.position, waiting[nearest[0]].position);
        int distanceBin = nearestDistance < 8f ? 0 : (nearestDistance < 20f ? 1 : 2);
        int queueBin = waiting.Count <= 1 ? 0 : (waiting.Count <= 3 ? 1 : 2);
        int congestion = 0;
        Vector3 taskPosition = waiting[nearest[0]].position;
        for (int i = 0; i < fleet.Count; i++)
        {
            if (fleet[i].id == robot.id) continue;
            if (AllocationMath.FlatDistance(fleet[i].position, taskPosition) <= 4f) congestion++;
        }
        int congestionBin = congestion <= 0 ? 0 : (congestion == 1 ? 1 : 2);
        return distanceBin + DistanceBins * queueBin + DistanceBins * QueueBins * congestionBin;
    }

    List<int> NearestIndices(RobotSnapshot robot, List<TaskSnapshot> waiting)
    {
        var order = new List<int>(waiting.Count);
        for (int i = 0; i < waiting.Count; i++) order.Add(i);
        order.Sort(delegate(int left, int right)
        {
            float dl = AllocationMath.FlatDistance(robot.position, waiting[left].position);
            float dr = AllocationMath.FlatDistance(robot.position, waiting[right].position);
            return dl.CompareTo(dr);
        });
        if (order.Count > MaxActions) order.RemoveRange(MaxActions, order.Count - MaxActions);
        return order;
    }

    int ArgMax(int stateId, int validActions)
    {
        int best = 0;
        float bestValue = q[stateId, 0];
        for (int action = 1; action < validActions; action++)
        {
            if (q[stateId, action] > bestValue)
            {
                bestValue = q[stateId, action];
                best = action;
            }
        }
        return best;
    }
}
// 11/28: TaskAllocators.cs and FleetCoordinator.csLowest-bid-wins pricing rule. The centralized arbitration (one robot at a time,
// claimed tasks removed before the next Select) lives in FleetCoordinator.AssignFreeRobots;
// this class is only the pricing. Bid = travel cost + workload penalty - priority discount.
// docs/auction_allocator_design.md: W = 3, P = 2, priority 1 = highest.
public sealed class AuctionAllocator : ITaskAllocator
{
    public string Name { get { return "auction"; } }

    public TaskDecision Select(RobotSnapshot robot, List<TaskSnapshot> waiting, List<RobotSnapshot> fleet)
    {
        int best = 0;
        float bestBid = Bid(robot, waiting[0]);
        for (int i = 1; i < waiting.Count; i++)
        {
            float bid = Bid(robot, waiting[i]);
            if (bid < bestBid)   // strict < keeps first-seen on ties; deterministic given list order
            {
                bestBid = bid;
                best = i;
            }
        }

        return new TaskDecision { waitingIndex = best, stateId = -1, action = -1, hasLearning = false, bid = bestBid };
    }

    static float Bid(RobotSnapshot robot, TaskSnapshot task)
    {
        return AllocationMath.FlatDistance(robot.position, task.position)
             + 3f * robot.workload
             - 2f * (4 - task.priority);
    }

    public void Observe(int stateId, int action, float reward, int nextStateId, int nextValidActions) { }

    public void Save() { }
}
