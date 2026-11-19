# Auction Allocator Design — CS 7075 Coordinated Autonomy

Status: Frozen design, implementation in progress
Owner: Robert Nicholl
Last revised: November 18, 2026

## Overview

Centralized market-based task allocator. Runs once per simulation tick.
Each unassigned task is offered to every idle robot; robots submit bids;
the lowest bidder wins the task. One task assignment per robot per tick.

## Bid Formula

    bid(robot, task) = manhattan(robot, task.pickup)
                     + W * robot.current_workload
                     - P * (4 - task.priority)

Parameters: W = workload penalty weight, P = priority discount weight.
Defaults: W = 3, P = 2. Priority levels are 1 (high) to 3 (low), so a
priority-1 task discounts its bid by 6, making it claimed earlier.

## Tie-Breaking

Deterministic: lowest robot identifier wins ties. This guarantees
reproducible runs across the 30-seed experimental design. No random
elements anywhere in the allocator.

## Task Model

Tasks arrive via a Poisson process (seeded). Each task has a pickup
cell, a dropoff cell, a priority level (1-3), and requires 2 timesteps
of dwell at pickup and dropoff.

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
4. Integration: 10-robot episode completes with all tasks assigned,
   zero unassigned leftovers, assignments logged.
5. Reproducibility: same seed produces identical assignment sequence.

## Baselines for Comparison (E1)

- Nearest-robot-first: greedy assignment by distance, no workload term.
- Random assignment: seeded uniform choice, the documented E4 substitute.
