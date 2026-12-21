import json
from pathlib import Path

import pytest

from app.runs import scoring

SCRIPTS_DIR = Path(__file__).resolve().parents[2] / "unity" / "Assets" / "Resources" / "night_scripts"


def sample_scripts() -> list[dict]:
    return [
        json.loads(path.read_text(encoding="utf-8"))
        for path in sorted(SCRIPTS_DIR.glob("*.json"))
    ]


def perfect_metrics(**overrides) -> dict:
    data = {
        "duration_seconds": 100.0,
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
    return data


def low_metrics() -> dict:
    """Score 55: no completion, no investigation, everything else full."""
    return {
        "duration_seconds": 0.0,
        "puzzle_total": 1,
        "puzzle_solved": 0,
        "hint_levels_used": 0,
        "wrong_attempts": 0,
        "item_interactions": 0,
        "investigations_total": 1,
        "investigations_done": 0,
        "abandoned": False,
    }


def abandoned_metrics() -> dict:
    return {
        "duration_seconds": 0.0,
        "puzzle_total": 0,
        "puzzle_solved": 0,
        "hint_levels_used": 0,
        "wrong_attempts": 0,
        "item_interactions": 0,
        "investigations_total": 0,
        "investigations_done": 0,
        "abandoned": True,
    }


@pytest.fixture()
def seeded(client, admin_headers):
    response = client.post(
        "/v1/admin/night-scripts",
        headers=admin_headers,
        json={"scripts": sample_scripts()},
    )
    assert response.status_code == 200, response.text
    body = response.json()
    assert body["imported"] == 2 and body["rejected"] == 0
    return body


def create_run(client, headers, player_id="player-run") -> str:
    response = client.post("/v1/runs", headers=headers, json={"player_id": player_id})
    assert response.status_code == 201, response.text
    return response.json()["run_id"]


def get_day(client, headers, run_id, day):
    return client.get(f"/v1/runs/{run_id}/days/{day}", headers=headers)


def complete_day(client, headers, run_id, day, metrics=None, survey=None):
    body = {"metrics": metrics if metrics is not None else perfect_metrics()}
    if survey is not None:
        body["survey"] = survey
    return client.post(f"/v1/runs/{run_id}/days/{day}/complete", headers=headers, json=body)


def play_day(client, headers, run_id, day, metrics=None, survey=None):
    payload = get_day(client, headers, run_id, day)
    assert payload.status_code == 200, payload.text
    response = complete_day(client, headers, run_id, day, metrics, survey)
    assert response.status_code == 200, response.text
    return response


# ---------------------------------------------------------------- admin scripts
def test_admin_import_update_and_list_night_scripts(client, admin_headers, unity_headers):
    scripts = sample_scripts()
    first = client.post("/v1/admin/night-scripts", headers=admin_headers, json={"scripts": scripts})
    assert first.status_code == 200
    assert first.json() == {"imported": 2, "updated": 0, "rejected": 0, "errors": []}

    second = client.post("/v1/admin/night-scripts", headers=admin_headers, json={"scripts": scripts})
    assert second.json()["imported"] == 0
    assert second.json()["updated"] == 2

    listing = client.get("/v1/admin/night-scripts", headers=admin_headers)
    assert listing.status_code == 200
    body = listing.json()
    assert body["total"] == 2
    assert [item["script_id"] for item in body["items"]] == ["ns_night1_v1", "example_multirooms_v1"]
    assert body["items"][0]["script"]["script_id"] == "ns_night1_v1"
    assert body["items"][0]["script"]["mechanisms"][0]["answer"]

    tier_two = client.get("/v1/admin/night-scripts", headers=admin_headers, params={"tier": 2})
    assert tier_two.json()["total"] == 1
    assert tier_two.json()["items"][0]["script_id"] == "example_multirooms_v1"

    forbidden = client.post(
        "/v1/admin/night-scripts", headers=unity_headers, json={"scripts": scripts}
    )
    assert forbidden.status_code == 403
    assert client.get("/v1/admin/night-scripts", headers=unity_headers).status_code == 403

    invalid = client.post(
        "/v1/admin/night-scripts",
        headers=admin_headers,
        json={"scripts": [{"script_id": "bad", "tier": 1}, scripts[0]]},
    )
    assert invalid.status_code == 200
    result = invalid.json()
    assert result["imported"] == 0 and result["updated"] == 1 and result["rejected"] == 1
    assert result["errors"][0]["index"] == 0
    assert "schema_version" in result["errors"][0]["message"]


# ------------------------------------------------------------------ run creation
def test_create_resume_run_and_day_payload(client, unity_headers, seeded):
    created = client.post("/v1/runs", headers=unity_headers, json={"player_id": "alice"})
    assert created.status_code == 201
    run = created.json()
    assert run["status"] == "active"
    assert run["day"] == 1 and run["cycle"] == 1 and run["lives"] == 3
    assert run["tier"] == 1 and run["skill_rating"] == 1200.0
    assert run["ending_id"] is None
    assert run["tier_curve"] == [1]
    assert run["cycle_scores"] == []

    again = client.post("/v1/runs", headers=unity_headers, json={"player_id": "alice"})
    assert again.status_code == 201
    assert again.json()["run_id"] == run["run_id"]

    resumed = client.get(f"/v1/runs/{run['run_id']}", headers=unity_headers)
    assert resumed.status_code == 200
    assert resumed.json()["run_id"] == run["run_id"]

    day = get_day(client, unity_headers, run["run_id"], 1)
    assert day.status_code == 200
    payload = day.json()
    assert payload["run_id"] == run["run_id"]
    assert payload["day"] == 1 and payload["cycle"] == 1 and payload["tier"] == 1
    assert payload["script"]["script_id"] == "ns_night1_v1"
    assert payload["script"]["mechanisms"][0]["answer"]
    assert payload["already_completed"] is False

    # Pending selection is stable when the same day is requested again.
    day_again = get_day(client, unity_headers, run["run_id"], 1)
    assert day_again.json()["script"]["script_id"] == "ns_night1_v1"

    mismatch = get_day(client, unity_headers, run["run_id"], 2)
    assert mismatch.status_code == 409
    assert mismatch.json()["error"]["code"] == "conflict"

    assert client.get("/v1/runs/run_missing", headers=unity_headers).status_code == 404
    assert client.post("/v1/runs", headers=unity_headers, json={}).status_code == 422
    assert client.get(f"/v1/runs/{run['run_id']}").status_code == 401


def test_no_content_returns_503(client, unity_headers):
    run_id = create_run(client, unity_headers, "empty-content")
    missing = get_day(client, unity_headers, run_id, 1)
    assert missing.status_code == 503
    assert missing.json()["error"]["code"] == "upstream_unavailable"
    assert client.post(
        f"/v1/runs/{run_id}/days/1/complete",
        headers=unity_headers,
        json={"metrics": perfect_metrics()},
    ).status_code == 503


def test_tier_fallback_uses_adjacent_tier(client, admin_headers, unity_headers):
    script = next(s for s in sample_scripts() if s["script_id"] == "example_multirooms_v1")
    assert client.post(
        "/v1/admin/night-scripts", headers=admin_headers, json={"scripts": [script]}
    ).status_code == 200
    run_id = create_run(client, unity_headers, "fallback")
    payload = get_day(client, unity_headers, run_id, 1)
    assert payload.status_code == 200
    assert payload.json()["script"]["script_id"] == "example_multirooms_v1"


# --------------------------------------------------------------------- settlement
def test_complete_scoring_lives_and_idempotency(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "bob")
    payload = get_day(client, unity_headers, run_id, 1).json()
    assert payload["script"]["estimated_seconds"] == 300

    first = complete_day(client, unity_headers, run_id, 1, perfect_metrics())
    assert first.status_code == 200
    body = first.json()
    result = body["day_result"]
    assert result["day"] == 1
    assert result["score"] == 100.0
    assert result["components"] == {
        "completion": 1.0,
        "speed": 1.0,
        "hint": 1.0,
        "mistake": 1.0,
        "investigation": 1.0,
    }
    assert result["lives_before"] == 3
    assert result["lives_after"] == 3
    assert result["lives_delta"] == 0
    assert result["tier"] == 1
    assert result["survey"] is None
    assert body["cycle"] is None
    assert body["ending"] is None
    assert body["next"] == {"day": 2, "cycle": 1}

    repeated = complete_day(client, unity_headers, run_id, 1, perfect_metrics())
    assert repeated.status_code == 200
    assert repeated.json() == body

    state = client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()
    assert state["day"] == 2 and state["lives"] == 3
    assert state["tier"] == result["next_tier"]
    assert state["tier_curve"] == [1, result["next_tier"]]
    assert state["cycle_scores"] == []

    container = client.app.state.container
    assert container.store.count("run_days", {"run_id": run_id}) == 1

    # The old day is no longer the current day, but the day 2 payload is available.
    assert get_day(client, unity_headers, run_id, 1).status_code == 409
    assert get_day(client, unity_headers, run_id, 2).status_code == 200


def test_survey_echo_and_next_tier_use_survey(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "survey")
    get_day(client, unity_headers, run_id, 1)
    response = complete_day(client, unity_headers, run_id, 1, perfect_metrics(), survey="easy")
    assert response.status_code == 200
    result = response.json()["day_result"]
    assert result["survey"] == "easy"
    expected_next = scoring.compute_next_tier(
        scoring.update_skill_rating(1200.0, 100.0, 1), 1, 2, "easy"
    )
    assert result["next_tier"] == expected_next
    assert client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()["tier"] == expected_next

    bad = complete_day(client, unity_headers, run_id, 2, perfect_metrics(), survey="great")
    assert bad.status_code == 422


def test_metrics_validation_and_day_conflicts(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "validation")
    assert complete_day(client, unity_headers, run_id, 2, perfect_metrics()).status_code == 409

    negative = perfect_metrics(duration_seconds=-1)
    bad = complete_day(client, unity_headers, run_id, 1, negative)
    assert bad.status_code == 422
    assert bad.json()["error"]["code"] == "validation_failed"

    impossible = perfect_metrics(puzzle_total=1, puzzle_solved=2)
    bad = complete_day(client, unity_headers, run_id, 1, impossible)
    assert bad.status_code == 422
    assert "puzzle_solved" in bad.json()["error"]["message"]

    impossible_inspect = perfect_metrics(investigations_total=1, investigations_done=2)
    assert complete_day(client, unity_headers, run_id, 1, impossible_inspect).status_code == 422

    hint_too_high = perfect_metrics(hint_levels_used=4)
    assert complete_day(client, unity_headers, run_id, 1, hint_too_high).status_code == 422


def test_abandon_lives_end1_and_ended_boundaries(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "abandon")
    for day, expected_after in ((1, 2), (2, 1), (3, 0)):
        get_day(client, unity_headers, run_id, day)
        response = complete_day(client, unity_headers, run_id, day, abandoned_metrics())
        assert response.status_code == 200
        result = response.json()["day_result"]
        assert result["score"] == 0.0
        assert result["lives_before"] - result["lives_after"] == 1
        assert result["lives_after"] == expected_after
        assert result["components"] == {
            "completion": 0.0,
            "speed": 0.0,
            "hint": 0.0,
            "mistake": 0.0,
            "investigation": 0.0,
        }
        if day < 3:
            assert response.json()["ending"] is None
            assert response.json()["next"] == {"day": day + 1, "cycle": 1}
        else:
            ending = response.json()["ending"]
            assert ending["ending_id"] == "end_1"
            assert ending["cycles_passed"] == 0
            assert ending["day"] == 3
            assert ending["title"] and ending["text"]
            assert response.json()["next"] is None
            assert response.json()["cycle"] is None

    state = client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()
    assert state["status"] == "ended"
    assert state["ending_id"] == "end_1"
    assert state["lives"] == 0

    # Idempotent even after the run ended.
    repeated = complete_day(client, unity_headers, run_id, 3, abandoned_metrics())
    assert repeated.status_code == 200
    assert repeated.json()["ending"]["ending_id"] == "end_1"

    assert get_day(client, unity_headers, run_id, 3).status_code == 409
    assert complete_day(client, unity_headers, run_id, 4, perfect_metrics()).status_code == 409


def test_cycle_pass_and_day16_has_no_cycle(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "cycle-pass")
    responses = []
    for day in range(1, 6):
        responses.append(play_day(client, unity_headers, run_id, day).json())
    for index in range(4):
        assert responses[index]["cycle"] is None
    fifth = responses[4]
    cycle = fifth["cycle"]
    assert cycle["cycle"] == 1
    assert cycle["scores"] == [100.0, 100.0, 100.0, 100.0, 100.0]
    assert cycle["average"] == 100.0
    assert cycle["threshold"] == 60.0
    assert cycle["passed"] is True
    assert len(cycle["tier_curve"]) == 5
    assert cycle["summary_text"]
    assert fifth["ending"] is None
    assert fifth["next"] == {"day": 6, "cycle": 2}

    state = client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()
    assert state["day"] == 6 and state["cycle"] == 2
    assert state["cycle_scores"] == [100.0]

    sixth = play_day(client, unity_headers, run_id, 6).json()
    assert sixth["cycle"] is None
    assert sixth["next"] == {"day": 7, "cycle": 2}


def _run_to_cycle3_fail(client, headers, player):
    run_id = create_run(client, headers, player)
    for day in range(1, 11):
        play_day(client, headers, run_id, day)
    for day in range(11, 15):
        play_day(client, headers, run_id, day, low_metrics())
    get_day(client, headers, run_id, 15)
    last = complete_day(client, headers, run_id, 15, abandoned_metrics())
    assert last.status_code == 200
    return last.json()


def test_cycle_fail_end2_end3_and_end4(client, unity_headers, seeded):
    # Cycle 1 passes, cycle 2 fails -> end_2 with 1 passed cycle.
    run2 = create_run(client, unity_headers, "end2")
    for day in range(1, 6):
        play_day(client, unity_headers, run2, day)
    for day in range(6, 10):
        play_day(client, unity_headers, run2, day, low_metrics())
    get_day(client, unity_headers, run2, 10)
    fail2 = complete_day(client, unity_headers, run2, 10, abandoned_metrics()).json()
    assert fail2["cycle"]["average"] == 44.0
    assert fail2["cycle"]["passed"] is False
    assert fail2["ending"]["ending_id"] == "end_2"
    assert fail2["ending"]["cycles_passed"] == 1
    assert fail2["ending"]["day"] == 10
    assert fail2["next"] is None

    # Two passed cycles, cycle 3 fails -> end_3.
    fail3 = _run_to_cycle3_fail(client, unity_headers, "end3")
    assert fail3["cycle"]["passed"] is False
    assert fail3["ending"]["ending_id"] == "end_3"
    assert fail3["ending"]["cycles_passed"] == 2
    assert fail3["ending"]["day"] == 15

    # Three passed cycles, then lives reach 0 on day 18 -> end_4.
    run4 = create_run(client, unity_headers, "end4")
    for day in range(1, 16):
        response = play_day(client, unity_headers, run4, day)
        if day == 15:
            body = response.json()
            assert body["cycle"]["passed"] is True
            assert body["next"] == {"day": 16, "cycle": 4}
    day16 = play_day(client, unity_headers, run4, 16, abandoned_metrics()).json()
    assert day16["cycle"] is None
    assert day16["ending"] is None
    assert day16["day_result"]["lives_after"] == 2
    day17 = play_day(client, unity_headers, run4, 17, abandoned_metrics()).json()
    assert day17["cycle"] is None and day17["ending"] is None
    assert day17["day_result"]["lives_after"] == 1
    day18 = play_day(client, unity_headers, run4, 18, abandoned_metrics()).json()
    assert day18["cycle"] is None
    assert day18["ending"]["ending_id"] == "end_4"
    assert day18["ending"]["cycles_passed"] == 3
    assert day18["ending"]["day"] == 18
    assert day18["next"] is None

    state = client.get(f"/v1/runs/{run4}", headers=unity_headers).json()
    assert state["status"] == "ended" and state["ending_id"] == "end_4"


def test_tier_adaptation_integration(client, unity_headers, seeded):
    run_id = create_run(client, unity_headers, "tiers")
    first = play_day(client, unity_headers, run_id, 1).json()
    expected_skill = scoring.update_skill_rating(1200.0, 100.0, 1)
    expected_next = scoring.compute_next_tier(expected_skill, 1, 2, None)
    assert first["day_result"]["next_tier"] == expected_next
    state = client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()
    assert state["tier"] == expected_next
    assert state["skill_rating"] == pytest.approx(expected_skill)

    for day in range(2, 6):
        body = play_day(client, unity_headers, run_id, day).json()
        if day == 5:
            assert body["cycle"]["passed"] is True
            # Day 6 starts cycle 2 and must be inside the 2..4 range.
            assert body["day_result"]["next_tier"] in (2, 3, 4)
            assert body["next"]["cycle"] == 2
            state = client.get(f"/v1/runs/{run_id}", headers=unity_headers).json()
            assert state["tier"] == body["day_result"]["next_tier"]
            assert 2 <= state["tier"] <= 4


# ------------------------------------------------------------ events + analytics
def test_events_accept_run_fields(client, unity_headers, admin_headers, seeded):
    run_id = create_run(client, unity_headers, "events")
    batch = {
        "events": [
            {
                "name": "day_started",
                "player_id": "events",
                "run_id": run_id,
                "day": 1,
                "cycle": 1,
                "payload": {"tier": 1},
            },
            {"name": "run_started", "player_id": "events", "run_id": run_id, "payload": {}},
        ]
    }
    ingested = client.post("/v1/events", headers=unity_headers, json=batch)
    assert ingested.status_code == 200
    assert ingested.json() == {"accepted": 2, "rejected": 0}

    container = client.app.state.container
    stored = container.store.find("events", {"run_id": run_id}, sort=("server_ts", 1))
    assert len(stored) == 2
    day_event = next(e for e in stored if e["name"] == "day_started")
    assert day_event["day"] == 1 and day_event["cycle"] == 1
    assert day_event["payload"] == {"tier": 1}
    assert any(e["name"] == "run_started" for e in stored)


def test_run_analytics_and_overview(client, unity_headers, admin_headers, seeded):
    run_id = create_run(client, unity_headers, "analytics")
    for day in range(1, 6):
        play_day(client, unity_headers, run_id, day, survey="ok")
    for day in range(6, 9):
        body = play_day(client, unity_headers, run_id, day, abandoned_metrics()).json()
        if day < 8:
            assert body["ending"] is None
        else:
            assert body["ending"]["ending_id"] == "end_2"

    # Create one more active run to check overview counters.
    active_id = create_run(client, unity_headers, "analytics-active")

    overview = client.get("/v1/analytics/overview", headers=admin_headers)
    assert overview.status_code == 200
    body = overview.json()
    assert body["runs_active"] == 1
    assert body["runs_ended"] == 1
    assert body["ending_distribution"] == {"end_1": 0, "end_2": 1, "end_3": 0, "end_4": 0}
    assert body["cycle_pass_rate"] == 1.0
    assert body["avg_days_per_run"] == 4.0

    report = client.get(f"/v1/analytics/runs/{run_id}", headers=admin_headers)
    assert report.status_code == 200
    data = report.json()
    assert data["run_id"] == run_id
    assert data["status"] == "ended"
    assert data["ending_id"] == "end_2"
    assert len(data["days"]) == 8
    assert [d["day"] for d in data["days"]] == list(range(1, 9))
    assert data["days"][0]["score"] == 100.0
    assert data["days"][0]["survey"] == "ok"
    assert data["days"][0]["lives"] == 3
    assert data["cycle_scores"][0]["cycle"] == 1
    assert data["cycle_scores"][0]["passed"] is True

    assert client.get(f"/v1/analytics/runs/{active_id}", headers=admin_headers).status_code == 200
    assert client.get("/v1/analytics/runs/run_missing", headers=admin_headers).status_code == 404
    assert client.get(f"/v1/analytics/runs/{run_id}", headers=unity_headers).status_code == 403
