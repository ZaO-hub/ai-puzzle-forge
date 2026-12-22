r"""Deterministic solver and validator for the mirror_light mechanism.

The mechanism is a small 2D grid. A beam enters ``start`` in direction
``start.dir`` (N/E/S/W), reflects off every mirror cell, and wins when it
reaches ``target``. Each mirror has exactly two orientations: ``/`` and ``\``.

This module is intentionally free of framework dependencies so the content
validator can use it without booting the app.
"""

from __future__ import annotations

from itertools import product
from typing import Any, Iterable

DIRECTIONS = ("E", "S", "W", "N")
_DELTAS = {"E": (0, 1), "S": (1, 0), "W": (0, -1), "N": (-1, 0)}
_REFLECT = {
    "/": {"E": "N", "N": "E", "W": "S", "S": "W"},
    "\\": {"E": "S", "S": "E", "W": "N", "N": "W"},
}
VALID_ORIENTATIONS = frozenset(_REFLECT)


def _coord(value: Any, name: str) -> tuple[int, int] | None:
    if not isinstance(value, dict):
        return None
    try:
        row = int(value["row"])
        col = int(value["col"])
    except (KeyError, TypeError, ValueError):
        return None
    if row < 0 or col < 0:
        return None
    return row, col


def _mirror_cells(params: dict[str, Any]) -> list[dict[str, Any]]:
    return [m for m in (params.get("mirrors") or []) if isinstance(m, dict)]


def trace(
    params: dict[str, Any],
    orientations: Iterable[str],
) -> tuple[bool, list[tuple[int, int, str]]]:
    """Trace the beam.

    Returns ``(hit_target, path)``. ``path`` contains the visited cells and the
    direction in which the beam left/entered each cell. If an orientation is
    invalid or the beam leaves the grid, the path still reflects what was
    traceable and ``hit_target`` is false.
    """
    cols = int(params.get("cols") or 0)
    rows = int(params.get("rows") or 0)
    start = _coord(params.get("start"), "start")
    target = _coord(params.get("target"), "target")
    if cols <= 0 or rows <= 0 or start is None or target is None:
        return False, []

    direction = str((params.get("start") or {}).get("dir") or "E")
    if direction not in _DELTAS:
        return False, []

    mirrors = _mirror_cells(params)
    values = [str(v) for v in orientations]
    if len(values) != len(mirrors) or any(v not in VALID_ORIENTATIONS for v in values):
        return False, []

    by_cell = {
        (int(m["row"]), int(m["col"])): values[index]
        for index, m in enumerate(mirrors)
        if m.get("row") is not None and m.get("col") is not None
    }

    row, col = start
    path: list[tuple[int, int, str]] = []
    seen: set[tuple[int, int, str]] = set()
    while 0 <= row < rows and 0 <= col < cols:
        if (row, col) == target:
            return True, path
        state = (row, col, direction)
        if state in seen:
            return False, path
        seen.add(state)
        path.append(state)

        if (row, col) in by_cell:
            direction = _REFLECT[by_cell[(row, col)]][direction]
        dr, dc = _DELTAS[direction]
        row += dr
        col += dc
    return False, path


def is_solved(params: dict[str, Any], orientations: Iterable[str]) -> bool:
    return trace(params, orientations)[0]


def solution_count(params: dict[str, Any], limit: int = 2) -> int:
    """Count distinct orientation assignments that reach the target.

    ``limit`` stops the search early (the validator only needs "unique?").
    """
    mirrors = _mirror_cells(params)
    if not mirrors:
        return 0
    count = 0
    for choices in product(VALID_ORIENTATIONS, repeat=len(mirrors)):
        if trace(params, choices)[0]:
            count += 1
            if count >= limit:
                break
    return count


def validate_params(params: dict[str, Any], answer: Iterable[str]) -> list[str]:
    """Return human-readable structural errors for a mirror_light mechanism."""
    errors: list[str] = []
    try:
        cols = int(params.get("cols"))
        rows = int(params.get("rows"))
    except (TypeError, ValueError):
        return ["cols/rows must be integers"]
    if cols < 1 or rows < 1:
        errors.append("cols/rows must be positive")
    if cols > 8 or rows > 8:
        errors.append("cols/rows should not exceed 8 for the current panel")
    if cols * rows > 49:
        errors.append("grid is too large for the current panel")

    start = _coord(params.get("start"), "start")
    target = _coord(params.get("target"), "target")
    if _coord(params.get("start"), "start") is None:
        errors.append("start must contain row/col")
    if target is None:
        errors.append("target must contain row/col")
    direction = str((params.get("start") or {}).get("dir") or "")
    if direction not in _DELTAS:
        errors.append("start.dir must be one of N/E/S/W")

    mirrors = _mirror_cells(params)
    if not mirrors:
        errors.append("mirrors must contain at least one mirror")
    seen_cells: set[tuple[int, int]] = set()
    seen_ids: set[str] = set()
    for index, mirror in enumerate(mirrors):
        mid = str(mirror.get("id") or "")
        if not mid:
            errors.append(f"mirrors[{index}].id is required")
        elif mid in seen_ids:
            errors.append(f"duplicate mirror id: {mid}")
        seen_ids.add(mid)
        try:
            row = int(mirror["row"])
            col = int(mirror["col"])
        except (KeyError, TypeError, ValueError):
            errors.append(f"mirrors[{index}] must contain row/col")
            continue
        if not (0 <= row < rows and 0 <= col < cols):
            errors.append(f"mirror {mid or index} is outside the grid")
        cell = (row, col)
        if cell in seen_cells:
            errors.append(f"duplicate mirror cell: {cell}")
        seen_cells.add(cell)
        if start is not None and cell == start:
            errors.append(f"mirror {mid or index} overlaps start")
        if target is not None and cell == target:
            errors.append(f"mirror {mid or index} overlaps target")
    if start is not None and target is not None and start == target:
        errors.append("start and target must be different cells")

    answer_list = [str(v) for v in answer]
    if len(mirrors) > 10:
        errors.append("too many mirrors for the brute-force validator")
    if len(answer_list) != len(mirrors):
        errors.append(f"answer length must equal mirror count ({len(mirrors)})")
    if any(v not in VALID_ORIENTATIONS for v in answer_list):
        errors.append("answer entries must be '/' or '\\\\'")
    if not errors and len(answer_list) == len(mirrors):
        hit, _ = trace(params, answer_list)
        if not hit:
            errors.append("answer does not route the beam to the target")
        elif solution_count(params, limit=2) > 1:
            errors.append("mirror layout has more than one solution")
    return errors
