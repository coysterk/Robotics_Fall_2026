using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

// Edited by coy: new script. Procedurally builds a warehouse layout (walls, delivery
// tasks with random priorities, and dynamic obstacles) then rescans the A* graph.
public class LevelGenerator : MonoBehaviour
{
    [Header("Layout")]
    [Tooltip("Width of the playable floor in Unity units.")]
    public int width = 30;
    [Tooltip("Depth of the playable floor in Unity units.")]
    public int depth = 20;
    [Tooltip("World-space center of the generated level.")]
    public Vector3 center = Vector3.zero;

    [Header("Walls")]
    [Tooltip("Prefab used for border and interior walls. If null, a plain cube is used.")]
    public GameObject wallPrefab;
    [Tooltip("Thickness/height of wall segments.")]
    public float wallThickness = 1f;
    [Tooltip("Height of wall segments.")]
    public float wallHeight = 2f;
    [Tooltip("Number of random interior wall segments (shelving rows) to add.")]
    public int interiorWallCount = 6;
    [Tooltip("Length of each interior wall segment.")]
    public float interiorWallLength = 6f;
    // Edited by coy: walls must be on a layer included in the Grid Graph's
    // Collision Testing -> Obstacle Layer Mask, otherwise Scan() ignores them.
    [Tooltip("Layer assigned to generated walls. Must be included in the Grid Graph's obstacle layer mask.")]
    public string wallLayerName = "Default";

    [Header("Delivery Tasks")]
    [Tooltip("Prefab used for delivery markers. If null, an empty GameObject with DeliveryTask is created.")]
    public GameObject taskMarkerPrefab;
    [Tooltip("How many DeliveryTask markers to scatter.")]
    public int taskCount = 8;
    [Tooltip("Minimum distance between generated task markers.")]
    public float minTaskSpacing = 2.5f;

    [Header("Dynamic Obstacles")]
    [Tooltip("Prefab used for moving obstacles. If null, a plain cube is used.")]
    public GameObject obstaclePrefab;
    [Tooltip("How many moving obstacles to spawn.")]
    public int dynamicObstacleCount = 4;
    [Tooltip("Movement distance range for dynamic obstacles.")]
    public Vector2 obstacleDistanceRange = new Vector2(3f, 8f);
    [Tooltip("Movement speed range for dynamic obstacles.")]
    public Vector2 obstacleSpeedRange = new Vector2(1f, 3f);

    [Header("Generation")]
    [Tooltip("Seed for deterministic layouts. Use -1 for a random seed each run.")]
    public int seed = 0;
    [Tooltip("Rescan the AstarPath graph after generation.")]
    public bool rescanOnGenerate = true;

    Transform levelRoot;
    readonly List<Vector3> placedTaskPositions = new List<Vector3>();

    void Start()
    {
        Generate();
    }

    [ContextMenu("Generate Level")]
    public void Generate()
    {
        // Edited by coy: support a fixed seed for repeatable demo layouts.
        if (seed >= 0) Random.InitState(seed);

        Clear();
        placedTaskPositions.Clear();

        levelRoot = new GameObject("GeneratedLevel").transform;

        BuildBorderWalls();
        BuildInteriorWalls();
        BuildDeliveryTasks();
        BuildDynamicObstacles();

        if (rescanOnGenerate && AstarPath.active != null)
        {
            // Edited by coy: force a full scan so generated walls are guaranteed to register,
            // even if the graph was previously scanned with a different layout.
            AstarPath.active.Scan();
        }
    }

    [ContextMenu("Clear Level")]
    public void Clear()
    {
        if (levelRoot != null)
        {
            DestroyImmediateOrRuntime(levelRoot.gameObject);
            levelRoot = null;
        }

        // Edited by coy: also remove a stray root left over from a previous play session.
        GameObject stray = GameObject.Find("GeneratedLevel");
        if (stray != null) DestroyImmediateOrRuntime(stray);
    }

    void DestroyImmediateOrRuntime(GameObject target)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            Object.DestroyImmediate(target);
            return;
        }
#endif
        Object.Destroy(target);
    }

    void BuildBorderWalls()
    {
        var wallsRoot = new GameObject("Walls").transform;
        wallsRoot.SetParent(levelRoot, false);

        float halfWidth = width * 0.5f;
        float halfDepth = depth * 0.5f;

        // North and south border walls run along X.
        SpawnWall(wallsRoot, center + new Vector3(0f, 0f, halfDepth), new Vector3(width + wallThickness, wallHeight, wallThickness));
        SpawnWall(wallsRoot, center + new Vector3(0f, 0f, -halfDepth), new Vector3(width + wallThickness, wallHeight, wallThickness));

        // East and west border walls run along Z.
        SpawnWall(wallsRoot, center + new Vector3(halfWidth, 0f, 0f), new Vector3(wallThickness, wallHeight, depth + wallThickness));
        SpawnWall(wallsRoot, center + new Vector3(-halfWidth, 0f, 0f), new Vector3(wallThickness, wallHeight, depth + wallThickness));
    }

    void BuildInteriorWalls()
    {
        if (interiorWallCount <= 0) return;

        var wallsRoot = new GameObject("InteriorWalls").transform;
        wallsRoot.SetParent(levelRoot, false);

        float halfWidth = width * 0.5f - wallThickness;
        float halfDepth = depth * 0.5f - wallThickness;

        for (int i = 0; i < interiorWallCount; i++)
        {
            Vector3 position = center + new Vector3(
                Random.Range(-halfWidth, halfWidth),
                0f,
                Random.Range(-halfDepth, halfDepth));

            // Edited by coy: alternate wall orientation so interior layout isn't uniform rows.
            bool horizontal = i % 2 == 0;
            Vector3 scale = horizontal
                ? new Vector3(interiorWallLength, wallHeight, wallThickness)
                : new Vector3(wallThickness, wallHeight, interiorWallLength);

            SpawnWall(wallsRoot, position, scale);
        }
    }

    void SpawnWall(Transform parent, Vector3 position, Vector3 scale)
    {
        GameObject wall = wallPrefab != null
            ? Object.Instantiate(wallPrefab, position, Quaternion.identity)
            : GameObject.CreatePrimitive(PrimitiveType.Cube);

        wall.transform.SetParent(parent, false);
        wall.transform.position = position;

        if (wallPrefab == null)
        {
            wall.transform.localScale = scale;
        }

        if (wall.GetComponent<Collider>() == null)
        {
            wall.AddComponent<BoxCollider>();
        }

        // Edited by coy: assign a configurable layer so it matches the Grid Graph's obstacle mask.
        int layer = LayerMask.NameToLayer(wallLayerName);
        wall.layer = layer >= 0 ? layer : LayerMask.NameToLayer("Default");
        wall.name = "Wall";
    }

    void BuildDeliveryTasks()
    {
        var tasksRoot = new GameObject("GeneratedTasks").transform;
        tasksRoot.SetParent(levelRoot, false);

        float halfWidth = width * 0.5f - wallThickness;
        float halfDepth = depth * 0.5f - wallThickness;

        int attempts = 0;
        int maxAttempts = taskCount * 20;
        int created = 0;

        while (created < taskCount && attempts < maxAttempts)
        {
            attempts++;
            Vector3 candidate = center + new Vector3(
                Random.Range(-halfWidth, halfWidth),
                0f,
                Random.Range(-halfDepth, halfDepth));

            if (!IsFarEnoughFromOtherTasks(candidate)) continue;

            // Edited by coy: reject candidate points that overlap a wall collider so a task
            // marker can never end up inside/behind a wall and become permanently unreachable.
            if (IsInsideWall(candidate)) continue;

            GameObject marker = taskMarkerPrefab != null
                ? Object.Instantiate(taskMarkerPrefab, candidate, Quaternion.identity)
                : new GameObject("task");

            marker.transform.SetParent(tasksRoot, false);
            marker.transform.position = candidate;
            marker.name = "task_" + created;

            DeliveryTask task = marker.GetComponent<DeliveryTask>();
            if (task == null) task = marker.AddComponent<DeliveryTask>();

            // Edited by coy: random priority 1 (high) to 3 (low) per task, per DeliveryTask contract.
            task.priority = Random.Range(1, 4);

            placedTaskPositions.Add(candidate);
            created++;
        }
    }

    bool IsFarEnoughFromOtherTasks(Vector3 candidate)
    {
        for (int i = 0; i < placedTaskPositions.Count; i++)
        {
            if (Vector3.Distance(placedTaskPositions[i], candidate) < minTaskSpacing) return false;
        }
        return true;
    }

    // Edited by coy: overlap check against wall colliders. Uses a small clearance radius so
    // markers aren't placed flush against a wall either, which can still clip pathfinding.
    bool IsInsideWall(Vector3 candidate)
    {
        float clearance = Mathf.Max(wallThickness, 1f);
        Collider[] hits = Physics.OverlapSphere(candidate, clearance);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].transform.IsChildOf(levelRoot) && hits[i].name == "Wall") return true;
        }
        return false;
    }

    void BuildDynamicObstacles()
    {
        if (dynamicObstacleCount <= 0) return;

        var obstaclesRoot = new GameObject("DynamicObstacles").transform;
        obstaclesRoot.SetParent(levelRoot, false);

        float halfWidth = width * 0.5f - wallThickness;
        float halfDepth = depth * 0.5f - wallThickness;

        for (int i = 0; i < dynamicObstacleCount; i++)
        {
            Vector3 position = center + new Vector3(
                Random.Range(-halfWidth, halfWidth),
                0f,
                Random.Range(-halfDepth, halfDepth));

            GameObject obstacle = obstaclePrefab != null
                ? Object.Instantiate(obstaclePrefab, position, Quaternion.identity)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            obstacle.transform.SetParent(obstaclesRoot, false);
            obstacle.transform.position = position;
            obstacle.name = "DynamicObstacle_" + i;

            if (obstacle.GetComponent<Collider>() == null)
            {
                obstacle.AddComponent<BoxCollider>();
            }

            // Edited by coy: moving obstacles need this component so AstarPath.UpdateGraphs()
            // is called as they move; without it AIPath has no idea the collider is there.
            if (obstacle.GetComponent<DynamicObstacle>() == null)
            {
                obstacle.AddComponent<DynamicObstacle>();
            }

            // Edited by coy: attach the existing back-and-forth mover with randomized direction/speed/distance.
            MoveBackAndForth8Directions mover = obstacle.GetComponent<MoveBackAndForth8Directions>();
            if (mover == null) mover = obstacle.AddComponent<MoveBackAndForth8Directions>();
            if (mover != null)
            {
                mover.moveDirection = RandomDirection();
                mover.distance = Random.Range(obstacleDistanceRange.x, obstacleDistanceRange.y);
                mover.speed = Random.Range(obstacleSpeedRange.x, obstacleSpeedRange.y);
            }
        }

        MoveBackAndForth8Directions.Direction8 RandomDirection()
        {
            var values = System.Enum.GetValues(typeof(MoveBackAndForth8Directions.Direction8));
            return (MoveBackAndForth8Directions.Direction8)values.GetValue(Random.Range(0, values.Length));
        }
    }
}