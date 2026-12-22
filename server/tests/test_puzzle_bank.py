import copy
import json

from app.config import REPO_ROOT
from app.nightgen import mirror

from app.puzzle_bank import PuzzleBank

BANK_PATH = REPO_ROOT / "content" / "puzzle-bank.json"


def load_bank() -> PuzzleBank:
    return PuzzleBank(BANK_PATH)


def test_puzzle_bank_has_ten_valid_pilots_toward_one_hundred():
    bank = load_bank()
    assert bank.validate() == []
    assert bank.bank_id == "mist_harbor_core"
    assert bank.target_size == 100
    assert len(bank.puzzles) == 10

    summary = bank.summary()
    assert summary["current_size"] == 10
    assert summary["remaining_to_target"] == 90
    assert set(summary["counts_by_difficulty"]) == {"1", "2", "3", "4", "5", "6"}
    assert all(count >= 1 for count in summary["counts_by_difficulty"].values())
    assert set(summary["counts_by_mechanism_type"]) == {
        "mirror_light",
        "switch_sequence",
        "symbol_lock",
        "slider",
    }
    assert all(count >= 1 for count in summary["counts_by_mechanism_type"].values())

    ids = {puzzle["id"] for puzzle in bank.puzzles}
    assert len(ids) == len(bank.puzzles)
    assert all(puzzle["design"]["catch"] for puzzle in bank.puzzles)
    assert all(puzzle["design"]["revelation"] for puzzle in bank.puzzles)
    assert all(len(puzzle["hint_ladder"]) >= 3 for puzzle in bank.puzzles)


def test_mirror_entries_are_unique_and_all_clues_are_transformations():
    bank = load_bank()
    for puzzle in bank.puzzles:
        if puzzle["mechanism_type"] == "mirror_light":
            assert mirror.validate_params(puzzle["params"], puzzle["answer"]) == []
            assert mirror.solution_count(puzzle["params"], 2) == 1
            continue
        runtime = bank.serialize(puzzle)
        assert runtime["clue"], puzzle["id"]
        raw_answer = "".join(puzzle["answer"])
        if len(puzzle["answer"]) >= 2:
            assert all(raw_answer not in line for line in runtime["clue"]), puzzle["id"]
        # A standalone clue is a derivation, not an answer copy.
        assert runtime["mechanism"]["answer"] == puzzle["answer"]


def test_draw_matches_player_level_and_is_deterministic():
    bank = load_bank()
    for level in range(1, 7):
        result = bank.draw(player_level=level, count=1, seed=f"level-{level}")
        assert result["returned"] == 1
        assert result["exact_difficulty"] is True
        puzzle = result["puzzles"][0]
        assert puzzle["difficulty"] == level
        assert puzzle["mechanism"]["params"] == puzzle["params"]
        assert puzzle["mechanism"]["answer"] == puzzle["answer"]

    first = bank.draw(player_level=1, room="lighthouse_hall", count=2, seed="same-seed")
    second = bank.draw(player_level=1, room="lighthouse_hall", count=2, seed="same-seed")
    assert [puzzle["id"] for puzzle in first["puzzles"]] == [
        puzzle["id"] for puzzle in second["puzzles"]
    ]
    assert {puzzle["mechanism_type"] for puzzle in first["puzzles"]} == {
        "mirror_light",
        "switch_sequence",
    }
    assert all(puzzle["difficulty"] == 1 for puzzle in first["puzzles"])


def test_draw_avoids_recent_ids_and_reports_fallback():
    bank = load_bank()
    first = bank.draw(player_level=1, room="lighthouse_hall", count=2, seed="avoid")
    used = [puzzle["id"] for puzzle in first["puzzles"]]

    # With only two tier-1 puzzles in this room, exact matching now falls back
    # to the nearest difficulty instead of silently repeating.
    next_draw = bank.draw(
        player_level=1,
        room="lighthouse_hall",
        count=1,
        seed="avoid",
        exclude_ids=used,
    )
    assert next_draw["returned"] == 1
    assert next_draw["puzzles"][0]["id"] not in used
    assert next_draw["exact_difficulty"] is False

    # Asking for no fallback and excluding the only exact puzzle exhausts the
    # pool; reuse is explicit rather than hidden.
    no_fallback = bank.draw(
        player_level=1,
        room="lighthouse_hall",
        count=1,
        seed="avoid",
        exclude_ids=used,
        fallback=False,
    )
    assert no_fallback["returned"] == 1
    assert no_fallback["reused_excluded"] is True
    assert no_fallback["puzzles"][0]["difficulty"] == 1


def test_room_distribution_prefers_distinct_mechanism_types():
    bank = load_bank()
    result = bank.room_distribution(
        room="lighthouse_hall", player_level=1, seed="room-distribution"
    )
    assert result["slot_count"] == 2
    assert result["returned"] == 2
    assert result["exact_difficulty"] is True
    assert len({puzzle["mechanism_type"] for puzzle in result["puzzles"]}) == 2
    assert set(result["mechanism_mix"]) == {"mirror_light", "switch_sequence"}

    # Tier 4 in the same room draws two different mechanisms again: symbol code
    # and slider arithmetic. This is the "same room, different distribution" rule.
    tier4 = bank.room_distribution(
        room="lighthouse_hall", player_level=4, seed="room-distribution"
    )
    assert tier4["returned"] == 2
    assert {puzzle["mechanism_type"] for puzzle in tier4["puzzles"]} == {
        "symbol_lock",
        "slider",
    }


def test_bank_validation_rejects_bad_content():
    payload = json.loads(BANK_PATH.read_text(encoding="utf-8"))
    bank = PuzzleBank(payload=payload)
    assert bank.validate() == []
    assert bank.summary()["current_size"] == 10

    bad = copy.deepcopy(payload)
    bad["puzzles"][0]["answer"] = ["\\", "/", "/"]
    assert any("mirror" in error for error in PuzzleBank(payload=bad).validate())

    bad = copy.deepcopy(payload)
    bad["puzzles"][1]["difficulty"] = 9
    assert any("difficulty" in error for error in PuzzleBank(payload=bad).validate())

    bad = copy.deepcopy(payload)
    bad["puzzles"][1]["id"] = bad["puzzles"][0]["id"]
    assert any("duplicate puzzle id" in error for error in PuzzleBank(payload=bad).validate())

    bad = copy.deepcopy(payload)
    bad["puzzles"][-1] = copy.deepcopy(bad["puzzles"][0])
    bad["puzzles"][-1]["id"] = "pb_duplicate_layout"
    errors = PuzzleBank(payload=bad).validate()
    assert any("duplicates puzzle" in error for error in errors)

    bad = copy.deepcopy(payload)
    bad["puzzles"][1]["hint_ladder"][0]["text"] = "顺序就是月、日、星。"
    assert any("leaks the full answer" in error for error in PuzzleBank(payload=bad).validate())

    bad = copy.deepcopy(payload)
    del bad["puzzles"][0]["design"]["revelation"]
    assert any("design.revelation" in error for error in PuzzleBank(payload=bad).validate())


def test_bank_api_lists_and_draws_by_player_level(client, unity_headers):
    listed = client.get("/v1/puzzle-bank", headers=unity_headers)
    assert listed.status_code == 200, listed.text
    body = listed.json()
    assert body["bank_id"] == "mist_harbor_core"
    assert body["returned"] == 10
    assert body["summary"]["target_size"] == 100
    assert body["validation_errors"] == []
    assert all(puzzle["clue"] is not None for puzzle in body["puzzles"])

    filtered = client.get(
        "/v1/puzzle-bank",
        headers=unity_headers,
        params={"player_level": 2, "room": "lighthouse_hall"},
    )
    assert filtered.status_code == 200
    filtered_body = filtered.json()
    assert filtered_body["returned"] == 2
    assert all(puzzle["difficulty"] == 2 for puzzle in filtered_body["puzzles"])
    assert all("lighthouse_hall" in puzzle["rooms"] for puzzle in filtered_body["puzzles"])

    drawn = client.get(
        "/v1/puzzle-bank/draw",
        headers=unity_headers,
        params={"player_level": 3, "room": "lighthouse_hall", "count": 2, "seed": "api"},
    )
    assert drawn.status_code == 200, drawn.text
    draw_body = drawn.json()
    assert draw_body["tier"] == 3
    assert draw_body["returned"] == 2
    assert draw_body["exact_difficulty"] is True
    assert len({puzzle["id"] for puzzle in draw_body["puzzles"]}) == 2
    assert len({puzzle["mechanism_type"] for puzzle in draw_body["puzzles"]}) == 2

    distribution = client.get(
        "/v1/puzzle-bank/rooms/lighthouse_hall/distribution",
        headers=unity_headers,
        params={"player_level": 4, "seed": "api"},
    )
    assert distribution.status_code == 200, distribution.text
    assert distribution.json()["returned"] == 2
    assert distribution.json()["room"] == "lighthouse_hall"

    assert client.get("/v1/puzzle-bank/draw", headers=unity_headers).status_code == 422
    assert (
        client.get(
            "/v1/puzzle-bank/draw", headers=unity_headers, params={"player_level": 7}
        ).status_code
        == 422
    )
    assert (
        client.get(
            "/v1/puzzle-bank/draw",
            headers=unity_headers,
            params={"player_level": 2, "room": "not_a_room"},
        ).status_code
        == 404
    )


def test_same_room_can_receive_different_mechanism_distributions(client, settings):
    container = client.app.state.container
    service = container.nightgen
    lighthouse = service.template("lighthouse_hall_v1")

    # The same room and the same player level can resolve to a switch or a
    # mirror puzzle, because the door/hall template is only a container.
    first = service._puzzle_overrides(lighthouse, 1, seed="s1")
    second = service._puzzle_overrides(lighthouse, 1, seed="s3")
    assert first["lock"]["id"] == "pb_switch_lantern_order"
    assert first["lock"]["mechanism_type"] == "switch_sequence"
    assert second["lock"]["id"] == "pb_mirror_first_light"
    assert second["lock"]["mechanism_type"] == "mirror_light"

    # The template's old mirror prose must not survive when the bank installs a
    # switch puzzle into the same hotspot.
    from app.nightgen import compose, templates, validate

    fills = templates.default_fills(lighthouse, 0)
    script = compose.compose_script(
        lighthouse,
        fills,
        tier=1,
        cycle=1,
        mechanism_overrides=first,
    )
    mechanism = script["mechanisms"][0]
    mechanism_hotspot = next(
        hotspot
        for hotspot in script["rooms"][0]["hotspots"]
        if hotspot["kind"] == "mechanism"
    )
    assert mechanism["type"] == "switch_sequence"
    assert mechanism["puzzle_id"] == "pb_switch_lantern_order"
    assert mechanism_hotspot["label"] == "点灯顺序"
    assert "点灯顺序" in mechanism["reward"]["message"]
    assert "镜阵" not in mechanism["reward"]["message"]
    assert mechanism["reject_message"] == "机关没有反应，答案不对。"
    assert validate.validate_scene_script(script).ok

    # A clue-card-backed slot must keep its type, otherwise the card text
    # cannot be derived from the mechanism.
    tool = service.template("tool_room_v1")
    tool_override = service._puzzle_overrides(tool, 1, seed="s1")
    assert tool_override["breaker"]["mechanism_type"] == "switch_sequence"


def test_on_demand_generation_uses_bank_for_matching_mechanisms(client, settings):
    container = client.app.state.container
    service = container.nightgen
    template = service.template("tool_room_v1")
    overrides = service._puzzle_overrides(template, 1, seed="override-test")
    assert set(overrides) == {"breaker"}
    assert overrides["breaker"]["id"] == "pb_switch_lantern_order"

    from app.nightgen import compose, templates, validate

    fills = templates.default_fills(template, 0)
    script = compose.compose_script(
        template,
        fills,
        tier=1,
        cycle=1,
        mechanism_overrides=overrides,
    )
    mechanism = script["mechanisms"][0]
    assert mechanism["puzzle_id"] == "pb_switch_lantern_order"
    assert mechanism["answer"] == ["moon", "sun", "star"]
    # Clue cards are still derived from the finally selected mechanism.
    assert {clue["id"] for clue in script["clues"]} == {
        "clue_breaker_legend",
        "clue_breaker_order",
    }
    assert all(mechanism["answer"][0] not in clue["text"] for clue in script["clues"])
    report = validate.validate_scene_script(script)
    assert report.ok, report.errors

    generated = service.generate_for_run(
        run_id="bank-run",
        day=1,
        tier=1,
        cycle=1,
        used_script_ids=[],
        recent_template_ids=[],
        recent_signatures=[],
        use_puzzle_bank=True,
        force_offline=True,
    )
    assert generated is not None
    generated_ids = {
        mechanism.get("puzzle_id")
        for mechanism in generated["script"]["mechanisms"]
        if mechanism.get("puzzle_id")
    }
    assert generated_ids
    assert generated_ids <= {puzzle["id"] for puzzle in service.puzzle_bank.puzzles}
