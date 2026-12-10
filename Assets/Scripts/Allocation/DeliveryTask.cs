using UnityEngine;

// Single-marker delivery. Not a pickup → dropoff pair.
// Priority 1 = highest, 3 = lowest. Default 3 keeps existing markers valid:
// the discount is the same on every task, so assignment order does not change.
public class DeliveryTask : MonoBehaviour
{
    [HideInInspector] public string taskId;
    [HideInInspector] public int arriveTick;
    [HideInInspector] public bool assigned;
    [HideInInspector] public bool completed;
    [HideInInspector] public bool failed;
    public int priority = 3;

    void OnDrawGizmos()
    {
        Gizmos.color = failed ? Color.red : (completed ? Color.gray : (assigned ? Color.cyan : Color.yellow));
        Gizmos.DrawWireSphere(transform.position, 0.6f);
    }
}
