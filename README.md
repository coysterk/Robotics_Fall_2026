# Coordinated Autonomy: Multi-Robot Task Allocation and Path Planning
## in a Simulated Fulfillment Center (CS 7075, Fall 2026)

Simulated AMR fleet coordination for a fulfillment center. Auction
allocation plus Cooperative A* path planning, benchmarked against greedy
and learned baselines.

## Project Abstract

Modern fulfillment centers depend on fleets of autonomous mobile robots
(AMRs) that must collectively retrieve, transport, and deliver inventory
while avoiding congestion and collisions. This project addresses the
multi-robot task allocation (MRTA) and multi-agent path finding (MAPF)
problem in a simulated fulfillment center: given a set of pick/deliver
tasks, a fleet of AMRs, and a shared warehouse floor plan, the system
must decide which robot performs which task and how each robot navigates
to complete all tasks efficiently and safely.

The solution combines two AI methods:
- a market-based auction algorithm for task allocation, in which robots
  bid on tasks based on estimated traversal cost and current workload, and
- heuristic search-based path planning (A* with a space-time reservation
  table, in the spirit of Cooperative A*) for collision-free navigation.

A learned task-selection policy serves as a comparison approach.
Dynamic obstacles represent human workers and stalled robots.

Results take the form of quantitative comparisons across experimental
conditions (static vs. dynamic environments; small vs. large fleets;
centralized auction vs. baseline allocation), measured by task completion
rate, makespan, mean robot idle time, path length, and collision count.

## Platform

Unity 6000.3.11f1 serves as the simulation and visualization platform
(platform change approved by the instructor, October 21, 2026). The
simulation core is a deterministic, seed-driven tick loop; the CSV event
log is the single source of truth, and the Unity visualization reads from
that log. Statistical analysis of experiment output is performed in
Python (pandas/matplotlib) over 30 seeded trials per configuration.
All contributors must run editor version 6000.3.11f1 exactly.

## Repository Layout

- docs/ — interface contract, auction allocator design, project plans
- configs/ — map configuration and the fixed 30-seed reproducibility set
- Assets/ — Unity project (scenes, scripts, simulation modules)

## Team

Robert Nicholl — Team Lead / Systems Architect
Project scoping; allocation module (auction); integration; experimental
design; results analysis; final report assembly

Anthony Quarshie — Software & Evaluation Engineer
Metrics instrumentation and logging pipeline; nearest-robot-first and
random-assignment baselines; statistical analysis across trial sets;
results tables and plots

Caleb Bryant — Experiment Operations Engineer
A* and Cooperative A* path planning with the space-time reservation
table (C# port); batch run harness and seed management; execution of the
experiment matrix; documentation and co-presentation

Coy Korak — Simulation & Visualization Engineer
Unity simulation scene and visualization; replay rendering of logged
episodes; dynamic obstacle presentation; recorded demonstration video

## Schedule (recovery plan, final deliverable December 6)

- Week of Nov 16 — Integration: allocator and planning ports, logging
  wired into the tick loop. Exit test: 10-robot episode, auction-assigned,
  collision-free, logged.
- Week of Nov 23 — Experiments: auction vs. nearest-robot-first over
  30 seeds; dynamic-obstacle comparison; scaling runs.
- Week of Nov 30 — Statistics freeze, final report, demo video,
  presentation rehearsal. No new experiments after Dec 4.

History note: canonical project history prior to November 18, 2026
lives in RustyBob79/CS7075-project.
