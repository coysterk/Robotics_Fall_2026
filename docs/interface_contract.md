from dataclasses import dataclass
from typing import Tuple, List, Set, Dict

Cell = Tuple[int, int]          # (x, y), x < width, y < height
TimeCell = Tuple[Cell, int]     # (cell, tick) for reservations

@dataclass
class Task:
    id: int
    pickup: Cell
    dropoff: Cell
    priority: int               # 1 high, 2 med, 3 low
    arrival_tick: int

@dataclass
class Robot:
    id: int
    position: Cell
    workload: int               # tasks currently assigned
    state: str                  # "idle", "to_pickup", "to_dropoff", "dwelling"

@dataclass
class Assignment:
    task_id: int
    robot_id: int
    tick: int

# Robert's side
def allocate(tasks: List[Task], robots: List[Robot], tick: int) -> List[Assignment:
    """Runs once per tick. Each unassigned task gets exactly one robot."""

# Caleb's side
def plan_path(start: Cell, goal: Cell,
              reservations: Set[TimeCell],
              tick: int) -> List[Cell]:
    """Returns ordered cells from start to goal, collision-free
    against reservations, or raises NoPathError. Never returns None."""
