# Allocation, baselines, and metrics (Anthony)

The Demo scene already has one `AIPath` robot (`SampleAgent`), moving obstacles, and a `destination` marker. This folder does not replace those scripts. `FleetCoordinator` drives the existing agent.

## What was added

| Path | Role |
| --- | --- |
| `Allocation/FleetCoordinator.cs` | Tick loop, fleet clone, task assignment, summary row |
| `Allocation/TaskAllocators.cs` | `nearest`, `random`, `auction`, and tabular Q-learning |
| `Allocation/DeliveryTask.cs` | Optional task marker |
| `Metrics/MetricsCsvProcessor.cs` | Validate and clean one CSV per run |
| `Metrics/SampleMetricsLogGenerator.cs` | 42-row format sample, no simulator |
| `Metrics/MetricsRunLogger.cs` | Live event log |
| `Metrics/Editor/MetricsSampleMenu.cs` | Menu: Warehouse → Write Sample Metrics Log |

Event columns are unchanged: `tick`, `robot_id`, `task_id`, `event_type`, `cell_x`, `cell_y`, plus `run_id`, `seed`, `allocator`, `planner`, `fleet_size`, `detail`.

`cell_x` / `cell_y` are world X / Z rounded to `cellSize` (default 1). The scene is a 3D A* graph, not the old 40×30 grid. `planner` is `astar_aipath` because that is the component in Demo.

## How to run it

1. Copy `Allocation/` and `Metrics/` into `Assets/Scripts/`.
2. Open `Assets/Scenes/Demo.unity`.
3. Create an empty object named `FleetCoordinator` and add the `FleetCoordinator` component.
4. Press Play.

On play it disables `SampleAgent` on each managed robot so the old single-target script does not fight the assignment. The component stays on the prefab. Clones are spawned only until `fleetSize` is reached (default 4, including the robot already in the scene). If the scene has no `DeliveryTask` objects, six markers are placed between the robot and the object named `destination`.

Logs land next to the Unity project, not inside `Assets`:

- `MetricsLogs/raw/<run_id>.csv`
- `MetricsLogs/clean/<run_id>.csv` (written only if validation passes)
- `MetricsLogs/run_summary.csv` (one appended row per play)
- `MetricsLogs/qlearning_qtable.csv` (only in Q-learning mode)

Stop play to flush a partial run. A finished run flushes itself when every task is complete.

## Modes

Inspector field `mode`:

- **Nearest** — a free robot takes the closest waiting task. E1 baseline.
- **Random** — a free robot takes a uniform waiting task. Seeded by `seed`. E1 baseline.
- **Auction** — a free robot takes the waiting task with the lowest bid. E1 central allocator.
- **QLearning** — tabular Q-learning. E4 policy.

Auction bid, lowest wins:

`distance + workload - (4 - priority) * 2`

Priority is clamped to 1..3. Priority 1 is highest and discounts by 6. Priority 3 is lowest and discounts by 2. `DeliveryTask.priority` defaults to 3, and the generator writes 3 on every marker it creates. The discount is then the same on every task, so the auction picks the same task nearest would. The 0.2 / 0.5 / 0.3 priority mix stays off until E1. Tasks are one marker each, not a pickup then a dropoff.

`workload` is the sum of flat distances already assigned to that robot. It is the same for every task that robot bids on, so it does not change which task it wins while priorities are uniform. An auction assignment logs `task_assigned` with `detail` set to `bid=<winning bid>`.

State, 27 values: distance bin to the nearest task (under 8, under 20, else), queue-depth bin (1, 2–3, 4+), robots within 4 m of that task (0, 1, 2+).

Action: which of the 4 nearest waiting tasks to take.

Reward, applied when the robot reaches the task:

`8 - 0.15 * travel ticks - 2 * conflicts during the task`

Learning rate 0.15, discount 0.9, epsilon starts at 0.30 and decays to 0.05. The table is reloaded on the next Play, so later runs keep training. For a comparison pass, check `evaluateOnly` (epsilon 0, table frozen). Delete `qlearning_qtable.csv` to reset training.

## What this does not own

- Cooperative A*, the reservation table, and D* Lite are not in this repo. Replan events here only mean the A* agent was told to search again after a robot overlap.
- `MoveBackAndForth8Directions`, the camera path, and `SampleAgent` were left as they are.
