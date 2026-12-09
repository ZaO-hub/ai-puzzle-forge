import pytest

from app.difficulty import (
    DEFAULT_RATING,
    attempt_score,
    difficulty_to_rating,
    expected_score,
    rating_to_difficulty,
    target_rating,
    update_player_rating,
    update_puzzle_rating,
)


def test_equal_ratings_mean_even_odds():
    assert expected_score(1200, 1200) == pytest.approx(0.5)


def test_target_rating_yields_seventy_percent():
    target = target_rating(DEFAULT_RATING)
    assert expected_score(DEFAULT_RATING, target) == pytest.approx(0.70, abs=0.001)
    assert target < DEFAULT_RATING  # the puzzle must be easier than the player


def test_difficulty_rating_roundtrip():
    for score in (1, 25, 50, 75, 100):
        assert rating_to_difficulty(difficulty_to_rating(score)) == score


def test_win_moves_player_up_loss_moves_down():
    up, delta_up = update_player_rating(1200, 1200, solved=True)
    down, delta_down = update_player_rating(1200, 1200, solved=False)
    assert up > 1200 and delta_up > 0
    assert down < 1200 and delta_down < 0


def test_upset_win_is_worth_more_than_expected_win():
    expected_win, _ = update_player_rating(1200, 1000, solved=True)
    upset_win, _ = update_player_rating(1200, 1600, solved=True)
    assert (upset_win - 1200) > (expected_win - 1200)


def test_puzzle_rating_calibrates_against_observations():
    # player much stronger than the puzzle: a solve is expected, rating barely moves
    easy, easy_delta = update_puzzle_rating(1000, 1500, solved=True)
    assert easy_delta < 0
    # a puzzle that keeps being solved by weaker players becomes easier
    harder, _ = update_puzzle_rating(1000, 900, solved=True)
    assert harder < 1000


def test_attempt_score_applies_hint_penalties():
    assert attempt_score(solved=False, hints_used=0, time_spent=10, estimated_seconds=100) == 0.0
    assert attempt_score(solved=True, hints_used=0, time_spent=10, estimated_seconds=100) == 100.0
    assert attempt_score(solved=True, hints_used=1, time_spent=10, estimated_seconds=100) == 80.0
    assert attempt_score(solved=True, hints_used=3, time_spent=10, estimated_seconds=100) == 55.0
    slow = attempt_score(solved=True, hints_used=0, time_spent=900, estimated_seconds=100)
    assert slow < 100.0
