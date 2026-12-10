from fastapi.testclient import TestClient


def test_health_and_meta_are_public(client: TestClient):
    health = client.get("/v1/health")
    assert health.status_code == 200
    assert health.json()["status"] == "ok"
    meta = client.get("/v1/meta")
    assert meta.status_code == 200
    body = meta.json()
    assert "sequence" in body["puzzle_types"]
    assert "session:write" in body["scopes"]


def test_missing_or_invalid_key_is_rejected(client: TestClient):
    assert client.get("/v1/puzzles").status_code == 401
    assert client.get("/v1/puzzles", headers={"X-API-Key": "nope"}).status_code == 401


def test_scope_enforcement(client: TestClient, unity_headers, admin_headers):
    payload = {"theme": "古墓探险", "difficulty": 40}
    assert client.post("/v1/puzzles/generate", headers=unity_headers, json=payload).status_code == 403
    assert client.get("/v1/analytics/overview", headers=unity_headers).status_code == 403
    assert client.post("/v1/puzzles/generate", headers=admin_headers, json=payload).status_code == 200


def test_generate_hides_answer_unless_admin(client: TestClient, admin_headers, unity_headers):
    public = client.post(
        "/v1/puzzles/generate", headers=admin_headers, json={"theme": "深海遗迹", "difficulty": 35}
    ).json()
    assert "answer" not in public

    private = client.post(
        "/v1/puzzles/generate",
        headers=admin_headers,
        json={"theme": "深海遗迹", "difficulty": 35, "include_solution": True},
    ).json()
    assert private["answer"]
    assert private["solution_steps"]

    # a non-admin cannot request the solution even if it asks for it
    forbidden = client.post(
        "/v1/puzzles/generate",
        headers=unity_headers,
        json={"theme": "深海遗迹", "difficulty": 35, "include_solution": True},
    )
    assert forbidden.status_code == 403


def test_catalogue_browsing(client: TestClient, admin_headers):
    for difficulty in (20, 60, 90):
        client.post(
            "/v1/puzzles/generate",
            headers=admin_headers,
            json={"theme": "蒸汽朋克", "puzzle_type": "sequence", "difficulty": difficulty},
        )
    listing = client.get("/v1/puzzles", headers=admin_headers, params={"type": "sequence"}).json()
    assert listing["total"] >= 3
    assert all(item["type"] == "sequence" for item in listing["items"])

    filtered = client.get(
        "/v1/puzzles", headers=admin_headers, params={"difficulty_min": 55, "difficulty_max": 100}
    ).json()
    assert filtered["total"] >= 1
    assert all(item["difficulty"] >= 55 for item in filtered["items"])

    first = listing["items"][0]
    detail = client.get(f"/v1/puzzles/{first['id']}", headers=admin_headers)
    assert detail.status_code == 200
    assert detail.json()["title"] == first["title"]
    assert client.get("/v1/puzzles/pz_missing", headers=admin_headers).status_code == 404


def test_reveal_is_audited(client: TestClient, admin_headers):
    puzzle = client.post(
        "/v1/puzzles/generate",
        headers=admin_headers,
        json={"theme": "星际拓荒", "puzzle_type": "cipher", "difficulty": 50, "include_solution": True},
    ).json()
    revealed = client.post(f"/v1/puzzles/{puzzle['id']}/reveal", headers=admin_headers)
    assert revealed.status_code == 200
    assert revealed.json()["answer"] == puzzle["answer"]

    container = client.app.state.container
    audits = container.store.find("audit_log", {"action": "puzzle.reveal"})
    assert len(audits) == 1
    assert audits[0]["puzzle_id"] == puzzle["id"]


def test_full_session_flow(client: TestClient, admin_headers, unity_headers):
    session = client.post(
        "/v1/sessions",
        headers=unity_headers,
        json={"player_id": "player-1", "size": 2, "theme": "古墓探险"},
    )
    assert session.status_code == 200
    body = session.json()
    assert len(body["puzzles"]) == 2
    assert body["status"] == "active"
    session_id = body["id"]
    puzzle_ids = body["puzzle_ids"]

    # escalating hints, one level per call
    for expected_level in (1, 2, 3):
        hint = client.post(
            f"/v1/sessions/{session_id}/hints",
            headers=unity_headers,
            json={"puzzle_id": puzzle_ids[0]},
        )
        assert hint.status_code == 200
        assert hint.json()["level"] == expected_level
    exhausted = client.post(
        f"/v1/sessions/{session_id}/hints", headers=unity_headers, json={"puzzle_id": puzzle_ids[0]}
    )
    assert exhausted.status_code == 409

    profile_before = client.get("/v1/players/player-1/profile", headers=unity_headers).json()

    wrong = client.post(
        f"/v1/sessions/{session_id}/attempts",
        headers=unity_headers,
        json={"puzzle_id": puzzle_ids[0], "answer": "一定不是这个答案", "time_spent_seconds": 12},
    )
    assert wrong.status_code == 200
    assert wrong.json()["correct"] is False
    assert wrong.json()["rating_after"] < profile_before["rating"]
    assert "解析" not in wrong.json()["feedback"]

    answer = client.post(f"/v1/puzzles/{puzzle_ids[0]}/reveal", headers=admin_headers).json()["answer"]
    correct = client.post(
        f"/v1/sessions/{session_id}/attempts",
        headers=unity_headers,
        json={"puzzle_id": puzzle_ids[0], "answer": answer, "time_spent_seconds": 80},
    )
    assert correct.status_code == 200
    payload = correct.json()
    assert payload["correct"] is True
    assert payload["hints_used"] == 3
    assert payload["score"] == 55.0
    assert payload["explanation"]
    assert payload["next_puzzle"] is not None

    # replaying a solved puzzle in the same session is rejected
    replay = client.post(
        f"/v1/sessions/{session_id}/attempts",
        headers=unity_headers,
        json={"puzzle_id": puzzle_ids[0], "answer": answer, "time_spent_seconds": 10},
    )
    assert replay.status_code == 409

    answer2 = client.post(f"/v1/puzzles/{puzzle_ids[1]}/reveal", headers=admin_headers).json()["answer"]
    final = client.post(
        f"/v1/sessions/{session_id}/attempts",
        headers=unity_headers,
        json={"puzzle_id": puzzle_ids[1], "answer": answer2, "time_spent_seconds": 120},
    ).json()
    assert final["session_complete"] is True
    assert final["next_puzzle"] is None

    finished = client.get(f"/v1/sessions/{session_id}", headers=unity_headers).json()
    assert finished["status"] == "completed"

    profile = client.get("/v1/players/player-1/profile", headers=unity_headers).json()
    assert profile["attempts"] == 3
    assert profile["solved"] == 2
    assert profile["best_streak"] >= 1
    assert profile["preferred_tags"]


def test_recommendations_are_explainable(client: TestClient, unity_headers, admin_headers):
    for difficulty in (30, 50, 70):
        client.post(
            "/v1/puzzles/generate",
            headers=admin_headers,
            json={"theme": "赛博都市", "puzzle_type": "riddle", "difficulty": difficulty},
        )
    response = client.get("/v1/players/newbie/recommendations", headers=unity_headers)
    assert response.status_code == 200
    body = response.json()
    assert body["target_rating"] < 1200
    assert body["items"]
    assert all(item["reason"] for item in body["items"])


def test_telemetry_and_analytics(client: TestClient, unity_headers, admin_headers):
    batch = {
        "events": [
            {"name": "hint_viewed", "player_id": "p", "payload": {"level": 1}},
            {"name": "level_abandoned", "player_id": "p", "payload": {"seconds": 240}},
            {"name": "", "player_id": "p"},
        ]
    }
    ingested = client.post("/v1/events", headers=unity_headers, json=batch)
    assert ingested.status_code == 200
    assert ingested.json() == {"accepted": 2, "rejected": 1}

    overview = client.get("/v1/analytics/overview", headers=admin_headers)
    assert overview.status_code == 200
    body = overview.json()
    assert body["active_players"] == 0  # no attempts were submitted
    assert len(body["daily"]) == 7
    assert body["llm_calls"] == 0


def test_admin_can_issue_and_revoke_keys(client: TestClient, admin_headers):
    created = client.post(
        "/v1/admin/keys",
        headers=admin_headers,
        json={"name": "ci-runner", "role": "analyst"},
    )
    assert created.status_code == 200
    body = created.json()
    assert body["api_key"].startswith("pf_test_")

    new_headers = {"X-API-Key": body["api_key"]}
    assert client.get("/v1/analytics/overview", headers=new_headers).status_code == 200
    assert client.get("/v1/puzzles", headers=new_headers).status_code == 403

    listed = client.get("/v1/admin/keys", headers=admin_headers).json()
    assert any(row["name"] == "ci-runner" for row in listed)
    assert all("hash" not in row for row in listed)

    revoked = client.delete(f"/v1/admin/keys/{body['key']['id']}", headers=admin_headers)
    assert revoked.status_code == 204
    assert client.get("/v1/analytics/overview", headers=new_headers).status_code == 401


def test_daily_challenge_is_deterministic(client: TestClient, admin_headers, unity_headers):
    for difficulty in (20, 40, 60, 80):
        client.post(
            "/v1/puzzles/generate",
            headers=admin_headers,
            json={"theme": "古墓探险", "puzzle_type": "cipher", "difficulty": difficulty},
        )
    first = client.get("/v1/sessions/daily", headers=unity_headers, params={"player_id": "daily-p", "size": 3}).json()
    second = client.get("/v1/sessions/daily", headers=unity_headers, params={"player_id": "daily-p", "size": 3}).json()
    assert first["mode"] == "daily"
    assert len(first["puzzles"]) == 3
    assert first["puzzle_ids"] == second["puzzle_ids"]


def test_validation_errors_use_error_envelope(client: TestClient, admin_headers):
    response = client.post("/v1/puzzles/generate", headers=admin_headers, json={"difficulty": 500})
    assert response.status_code == 422
    body = response.json()["error"]
    assert body["code"] == "validation_failed"
    assert body["details"]["errors"]
