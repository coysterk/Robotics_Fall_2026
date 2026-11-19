using UnityEngine;

// A pickup or drop-off marker the fleet can be assigned to.
// Drop this on an empty object in the scene, or let FleetCoordinator generate markers.
public class DeliveryTask : MonoBehaviour
{
    [HideInInspector] public string taskId;
    [HideInInspector] public int arriveTick;
    [HideInInspector] public bool assigned;
    [HideInInspector] public bool completed;

    void OnDrawGizmos()
    {
        Gizmos.color = completed ? Color.gray : (assigned ? Color.cyan : Color.yellow);
        Gizmos.DrawWireSphere(transform.position, 0.6f);
    }
}
