# Auction Allocator Design — CS 7075 Coordinated Autonomy

Status: Frozen design, implementation in progress
Owner: Robert Nicholl
Last revised: November 21, 2026 — distance metric and priority
convention synced to implementation per pre-exit-test review

## Overview

Centralized market-based task allocator. Runs once per simulation tick.
Each unassigned task is offered to every idle robot; robots submit bids;
the lowest bidder wins the task. One task assignment per robot per tick.

## Bid Formula

    bid(robot, task) = euclidean_xz(robot.position, task.pickup)
                     + W * robot.workload
                     - P * (4 - task.priority)

Distance is Euclidean over the x/z plane, matching FlatDistance in
AllocationMath (Unity world coordinates). Cell-based Manhattan distance
was considered and dropped to keep the bid consistent with the path
planner's cost basis.

Parameters: W = workload penalty weight, P = priority discount weight.
Defaults: W = 3, P = 2. Priority levels are integers 1–3, where **1 is the
highest urgency** and 3 is the lowest. The discount term is therefore
-P * (4 - priority), so a priority-1 task discounts its bid by 6, making it
claimed earlier under contention. This convention is canonical for all code,
configs, and analysis; the map configuration template has been corrected to
match.

**Implementation status (updated Nov 21):** the priority field is being threaded
into DeliveryTask/TaskSnapshot today with a uniform default of 3 (lowest urgency);
the generator's priority distribution (0.2 / 0.5 / 0.3) activates at E1, where
priority differentiation is actually tested.

## Tie-Breaking

Deterministic: lowest robot identifier wins ties. This guarantees
reproducible runs across the 30-seed experimental design. No random
elements anywhere in the allocator.

Implementation note: the tick loop performs arbitration by iterating
idle robots in ascending robot-ID order, calling Select for each and
removing the claimed task from the waiting list before the next robot
selects. This sequential auction yields one assignment per robot per
tick, and the lowest-ID tie-break falls out of the iteration order.

## Task Model

Tasks arrive via a Poisson process (seeded). Each task has a pickup
cell, a dropoff cell, a priority level (1-3), and requires 2 timesteps
of dwell at pickup and dropoff.

**Implementation status (updated Nov 21):** the exit test runs with a fixed
task set (all arriveTick = 0) and single-marker deliveries — no Poisson
arrivals, no pickup/dropoff pairing, no dwell. Poisson arrivals and the
pickup→dropoff model with 2-tick dwell activate at E1; pairing vs.
doc-amendment decision pending (raised to Coy Nov 21).

## Interface Contract Summary

- Inputs per tick: list of idle robots (id, cell, workload), list of
  unassigned tasks (id, pickup, dropoff, priority).
- Outputs: assignment list (robot_id, task_id) consumed by the planning
  module, which then plans paths against the reservation table.
- Logging: every assignment event written to the CSV event log with
  tick, robot_id, task_id, and bid value.

## Test Plan

1. Unit: bid formula returns expected values for known robot/task pairs.
2. Unit: tie-break resolves to lowest robot id under identical bids.
3. Unit: priority-1 task is assigned before priority-3 under contention.
   (deferred to E1 — priority field inactive at exit test)
5. Integration: 10-robot episode completes with all tasks assigned,
   zero unassigned leftovers, assignments logged.
6. Reproducibility: same seed produces identical assignment sequence.

## Baselines for Comparison (E1)

- Nearest-robot-first: greedy assignment by distance, no workload term.
- Random assignment: seeded uniform choice, the documented E4 substitute.
