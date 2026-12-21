from types import SimpleNamespace

from app.runs import scoring


def metrics(**overrides):
    data = {
        "duration_seconds": 300.0,
        "puzzle_total": 1,
        "puzzle_solved": 1,
        "hint_levels_used": 0,
        "wrong_attempts": 0,
        "item_interactions": 0,
        "investigations_total": 1,
        "investigations_done": 1,
        "abandoned": False,
    }
    data.update(overrides)
    return SimpleNamespace(**data)


def test_perfect_score_is_100():
    score, components = scoring.compute_day_score(metrics(), 300)
    assert score == 100.0
    assert components == {
        "completion": 1.0,
        "speed": 1.0,
        "hint": 1.0,
        "mistake": 1.0,
        "investigation": 1.0,
    }


def test_original_weights_are_restored():
    # C=0, T=1, H=1, M=1, I=0 -> 100 * (0.25 + 0.15 + 0.15) = 55.0
    score, components = scoring.compute_day_score(
        metrics(puzzle_total=1, puzzle_solved=0, investigations_total=1, investigations_done=0),
        300,
    )
    assert components["completion"] == 0.0
    assert components["investigation"] == 0.0
    assert score == 55.0

    # C=1, T=1, H=1, M=1, I=0 -> 90.0 (completion is 35%, mistake is 15%)
    score, _ = scoring.compute_day_score(
        metrics(puzzle_total=1, puzzle_solved=1, investigations_total=1, investigations_done=0),
        300,
    )
    assert score == 90.0


def test_speed_penalty_and_clamps():
    _, components = scoring.compute_day_score(metrics(duration_seconds=300.0), 300)
    assert components["speed"] == 1.0
    _, components = scoring.compute_day_score(metrics(duration_seconds=450.0), 300)
    assert components["speed"] == 0.75
    _, components = scoring.compute_day_score(metrics(duration_seconds=600.0), 300)
    assert components["speed"] == 0.5
    _, components = scoring.compute_day_score(metrics(duration_seconds=1200.0), 300)
    assert components["speed"] == 0.0


def test_hint_and_mistake_clamps():
    _, components = scoring.compute_day_score(metrics(hint_levels_used=3), 300)
    assert components["hint"] == 0.55
    _, components = scoring.compute_day_score(metrics(hint_levels_used=10), 300)
    assert components["hint"] == 0.3
    _, components = scoring.compute_day_score(metrics(wrong_attempts=2), 300)
    assert components["mistake"] == 0.84
    _, components = scoring.compute_day_score(metrics(wrong_attempts=100), 300)
    assert components["mistake"] == 0.3


def test_investigation_zero_total_is_full_marks():
    _, components = scoring.compute_day_score(
        metrics(investigations_total=0, investigations_done=0), 300
    )
    assert components["investigation"] == 1.0
    _, components = scoring.compute_day_score(
        metrics(investigations_total=4, investigations_done=3), 300
    )
    assert components["investigation"] == 0.75


def test_round_half_up():
    assert scoring.round1(1.25) == 1.3
    assert scoring.round1(1.24) == 1.2
    assert scoring.round_int(1.5) == 2
    assert scoring.round_int(2.5) == 3
    assert scoring.round_int(0.5) == 1
    assert scoring.round_int(-1.5) == -2


def test_cycle_and_tier_ranges():
    assert [scoring.cycle_of_day(d) for d in (1, 5, 6, 10, 11, 15, 16, 21)] == [1, 1, 2, 2, 3, 3, 4, 4]
    assert scoring.cycle_range(1) == (1, 3)
    assert scoring.cycle_range(5) == (1, 3)
    assert scoring.cycle_range(6) == (2, 4)
    assert scoring.cycle_range(11) == (3, 5)
    assert scoring.cycle_range(16) == (4, 6)
    assert scoring.nearest_tier(1000) == 1
    assert scoring.nearest_tier(1050) == 2
    assert scoring.nearest_tier(1500) == 6
    assert scoring.nearest_tier(900) == 1


def test_skill_rating_update_and_clamp():
    updated = scoring.update_skill_rating(1200.0, 100.0, 1)
    assert 1200.0 < updated < 1210.0
    assert scoring.update_skill_rating(800.0, 0.0, 6) == 800.0
    assert scoring.update_skill_rating(1600.0, 100.0, 1) == 1600.0


def test_next_tier_smoothing_survey_boundary_and_range():
    # Day 2 within cycle 1: one-tier smoothing.
    assert scoring.compute_next_tier(1600.0, 1, 2, None) == 2
    # Cycle boundary day 6 jumps to the new cycle range (2..4).
    assert scoring.compute_next_tier(1600.0, 2, 6, None) == 4
    # Cycle range clamp on day 11 (cycle 3 starts at tier 3).
    assert scoring.compute_next_tier(800.0, 2, 11, None) == 3
    # Survey correction: current 3, hard(-1)=2, behaviour 4 -> round((4+2)/2)=3.
    assert scoring.compute_next_tier(1600.0, 3, 7, "hard") == 3
    # easy(+1) pushes up when target is high.
    assert scoring.compute_next_tier(1600.0, 3, 7, "easy") == 4
    # ok is neutral.
    assert scoring.compute_next_tier(1600.0, 3, 7, "ok") == 4


def test_fog_tide_and_endings():
    assert scoring.fog_next_tier(3, 16) == 3
    assert scoring.fog_next_tier(3, 17) == 3
    assert scoring.fog_next_tier(3, 20) == 4
    assert scoring.fog_next_tier(3, 25) == 5
    assert scoring.fog_next_tier(6, 30) == 6
    assert [scoring.ending_id_for(n) for n in (0, 1, 2, 3, 4)] == [
        "end_1",
        "end_2",
        "end_3",
        "end_4",
        "end_4",
    ]


def test_cycle_average_rounding():
    assert scoring.cycle_average([55.0, 55.0, 55.0, 55.0, 0.0]) == 44.0
    assert scoring.cycle_average([100.0, 100.0, 100.0, 100.0, 100.0]) == 100.0
    assert scoring.cycle_average([99.0, 99.0, 99.0, 99.0, 99.1]) == 99.0
