using UnityEngine;

using Pathfinding;

public class SampleAgent : MonoBehaviour
{
    [Header("Target Settings")]
    [Tooltip("The Transform the agent should move toward.")]
    public Transform targetDestination;

    [Tooltip("How frequently (in seconds) the agent should recalculate its path.")]
    public float repathRate = 0.5f;

    private IAstarAI ai;
    private float nextRepathTime;

    void Awake()
    {
        // Automatically grab the AI component (AIPath, RichAI, or AILerp)
        ai = GetComponent<IAstarAI>();
    }

    void OnEnable()
    {
        // Listen for when the path is calculated (optional debugging)
        if (ai != null) ai.onSearchPath += UpdateDestination;
    }

    void OnDisable()
    {
        if (ai != null) ai.onSearchPath -= UpdateDestination;
    }

    void Update()
    {
        // Periodically trigger a path search if a target exists
        if (targetDestination != null && Time.time >= nextRepathTime)
        {
            nextRepathTime = Time.time + repathRate;

            // Forces the agent to calculate a new path immediately
            ai.SearchPath();
        }
    }

    void UpdateDestination()
    {
        if (targetDestination != null && ai != null)
        {
            // Set the target position for the A* agent
            ai.destination = targetDestination.position;
        }
    }
}
