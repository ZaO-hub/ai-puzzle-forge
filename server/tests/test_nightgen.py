import copy
import json
from dataclasses import replace
from pathlib import Path
from types import SimpleNamespace

from fastapi.testclient import TestClient

from app.config import REPO_ROOT
from app.main import create_app
from app.nightgen import compose, mirror, narrative, templates, validate
from app.nightgen.service import NightgenService


def container_of(client):
    return client.app.state.container


def valid_script(container, template_id="lighthouse_hall_v1", tier=1, cycle=1, variant=0):
    template = container.nightgen.template(template_id)
    fills = templates.default_fills(template, variant)
    return compose.compose_script(template, fills, tier=tier, cycle=cycle, source="template")


def test_all_six_templates_pass_self_check(client):
    container = container_of(client)
    names = sorted(container.nightgen.templates)
    assert names == [
        "lighthouse_hall_v1",
        "power_room_v1",
        "signal_room_v1",
        "stairwell_v1",
        "tide_room_v1",
        "tool_room_v1",
    ]
    for name in names:
        report = container.nightgen.validate_template(name)
        assert report.ok, (name, report.errors)
        assert report.stats.get("bfs_solved") is True, name
        assert report.stats.get("room_count") == 1


def test_offline_generate_all_templates_all_tiers(client):
    container = container_of(client)
    report = container.nightgen.generate_batch(count=1, force_offline=True)
    assert report["errors"] == []
    assert report["requested"] >= 30
    assert report["ok"] == report["requested"]
    generated = report["generated"]
    assert len({item["template_id"] for item in generated}) == 6
    assert all(item["source"] == "template" for item in generated)
    assert all(item["bfs_solved"] is True for item in generated)
    assert all(item["warnings"] == [] for item in generated)
    stored = container.store.find("night_scripts")
    assert len(stored) == report["ok"]
    for doc in stored:
        script = doc["script"]
        assert script["schema_version"] == 1
        assert script["goals"]
        assert script["mechanisms"]
        assert doc["validation"]["ok"] is True
        assert doc["fills_hash"]
        assert doc["prompt_version"]
        assert doc["source"] == "template"
    hotspot_counts = {item["hotspot_count"] for item in generated}
    assert len(hotspot_counts) > 1


def test_same_template_tier_cycle_five_distinct_variants(client):
    container = container_of(client)
    report = container.nightgen.generate_batch(
        template_id="lighthouse_hall_v1", tier=2, cycle=1, count=5, force_offline=True
    )
    assert report["errors"] == []
    assert report["ok"] == 5
    ids = [item["script_id"] for item in report["generated"]]
    hashes = [item["fills_hash"] for item in report["generated"]]
    assert len(set(ids)) == 5
    assert len(set(hashes)) == 5
    assert all(item["tier"] == 2 and item["cycle"] == 1 for item in report["generated"])
    stored = container.store.find("night_scripts", {"tier": 2})
    assert len(stored) == 5
    assert all(doc["cycle_min"] == 1 and doc["cycle_max"] == 1 for doc in stored)


def test_repeated_generation_updates_instead_of_duplicating(client):
    container = container_of(client)
    first = container.nightgen.generate_batch(
        template_id="tool_room_v1", tier=1, cycle=1, count=2, force_offline=True
    )
    second = container.nightgen.generate_batch(
        template_id="tool_room_v1", tier=1, cycle=1, count=2, force_offline=True
    )
    assert first["ok"] == 2 and second["ok"] == 2
    assert {g["script_id"] for g in first["generated"]} == {
        g["script_id"] for g in second["generated"]
    }
    assert container.store.count("night_scripts", {"tier": 1}) == 2


def _fake_fills(client, template_id="lighthouse_hall_v1", variant=7):
    container = container_of(client)
    template = container.nightgen.template(template_id)
    return templates.default_fills(template, variant)


class FakeLLM:
    def __init__(self, responses):
        self.available = True
        self.responses = list(responses)
        self.calls = []

    def complete_json(self, **kwargs):
        self.calls.append(kwargs)
        if not self.responses:
            return None
        response = self.responses.pop(0)
        return response


def test_llm_valid_fills_are_used(client, settings):
    container = container_of(client)
    fake = FakeLLM([SimpleNamespace(data=_fake_fills(client), model="fake-model")])
    service = NightgenService(settings, container.store, fake, container.runs)
    report = service.generate_batch(
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=1, force_offline=False,
        fill_layout_bank=False,
    )
    assert report["ok"] == 1 and report["errors"] == []
    assert report["generated"][0]["source"] == "llm"
    assert report["generated"][0]["model"] == "fake-model"
    assert len(fake.calls) == 1
    assert fake.calls[0]["purpose"] == "nightgen.fills"
    doc = container.store.find("night_scripts", {"tier": 1})[0]
    assert doc["source"] == "llm" and doc["model"] == "fake-model"
    assert doc["script"]["meta"]["source"] == "llm"


def test_llm_invalid_fills_retry_then_fallback(client, settings):
    container = container_of(client)
    fake = FakeLLM(
        [
            SimpleNamespace(data={"items": {}}, model="fake-model"),
            SimpleNamespace(data={"items": {}}, model="fake-model"),
        ]
    )
    service = NightgenService(settings, container.store, fake, container.runs)
    report = service.generate_batch(
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=1, force_offline=False,
        fill_layout_bank=False,
    )
    assert report["ok"] == 1 and report["errors"] == []
    assert report["generated"][0]["source"] == "template"
    assert len(fake.calls) == 2
    doc = container.store.find("night_scripts", {"tier": 1})[0]
    assert doc["source"] == "template" and doc["script"]["meta"]["source"] == "template"


def test_llm_none_falls_back_to_template(client, settings):
    container = container_of(client)
    fake = FakeLLM([None, None])
    service = NightgenService(settings, container.store, fake, container.runs)
    report = service.generate_batch(
        template_id="tide_room_v1", tier=2, cycle=1, count=1, force_offline=False
    )
    assert report["ok"] == 1
    assert report["generated"][0]["source"] == "template"
    assert len(fake.calls) == 2


def test_validator_rejects_fill_errors(client):
    container = container_of(client)
    template = container.nightgen.template("lighthouse_hall_v1")
    fills = templates.default_fills(template, 0)
    missing = copy.deepcopy(fills)
    del missing["items"]["tool"]
    assert not validate.validate_fills(template, missing).ok

    bad_label = copy.deepcopy(fills)
    bad_label["items"]["tool"] = "不在选项里的工具"
    report = validate.validate_fills(template, bad_label)
    assert not report.ok and any("item.tool" in e or "items.tool" in e for e in report.errors)

    symbol_template = container.nightgen.template("signal_room_v1")
    symbol_fills = templates.default_fills(symbol_template, 0)
    bad_order = copy.deepcopy(symbol_fills)
    bad_order["symbols"]["order"] = ["○", "○", "□"]
    report = validate.validate_fills(symbol_template, bad_order)
    assert not report.ok and any("unique" in e or "domain" in e for e in report.errors)

    too_long = copy.deepcopy(fills)
    too_long["texts"]["intro"] = "很长" * 100
    report = validate.validate_fills(template, too_long)
    assert not report.ok and any("max_len" in e for e in report.errors)


def test_validator_rejects_bad_scene_scripts(client):
    container = container_of(client)
    base = valid_script(container)
    assert validate.validate_scene_script(base).ok

    unknown_item = copy.deepcopy(base)
    unknown_item["rooms"][0]["hotspots"][0]["effects"].append(
        {"op": "give_item", "item": "does_not_exist"}
    )
    report = validate.validate_scene_script(unknown_item)
    assert not report.ok and any("effect.item_unknown" in e for e in report.errors)

    bad_flag = copy.deepcopy(base)
    bad_flag["rooms"][0]["hotspots"][1]["requires"] = ["never_produced_flag"]
    report = validate.validate_scene_script(bad_flag)
    assert not report.ok and any("flag.requires.unproducible" in e for e in report.errors)

    unreachable = copy.deepcopy(base)
    signal_stand = next(h for h in unreachable["rooms"][0]["hotspots"] if h["id"] == "signal_stand")
    signal_stand["requires"] = ["lantern_placed"]
    report = validate.validate_scene_script(unreachable)
    assert not report.ok and any("bfs.goals" in e for e in report.errors)

    leak = copy.deepcopy(base)
    lock_answer = "".join(leak["mechanisms"][0]["answer"])
    leak["narrative"]["intro"] = "其实答案就是" + lock_answer
    report = validate.validate_scene_script(leak)
    assert not report.ok and any("leak.answer" in e for e in report.errors)

    bad_answer = copy.deepcopy(base)
    bad_answer["mechanisms"][0]["answer"] = ["x"]
    report = validate.validate_scene_script(bad_answer)
    assert not report.ok and any("mechanism.mirror" in e for e in report.errors)

    bad_meta = copy.deepcopy(base)
    bad_meta["meta"]["hotspot_count"] = 999
    report = validate.validate_scene_script(bad_meta)
    assert not report.ok and any("difficulty.hotspot_count" in e for e in report.errors)

    bad_goal = copy.deepcopy(base)
    bad_goal["goals"] = ["nobody_sets_this"]
    report = validate.validate_scene_script(bad_goal)
    assert not report.ok and any("goal.unproducible" in e for e in report.errors)


def test_mirror_light_is_unique_and_generated_clues_are_not_raw_answers(client):
    container = container_of(client)

    lighthouse = valid_script(container)
    mechanism = lighthouse["mechanisms"][0]
    assert mechanism["type"] == "mirror_light"
    assert mechanism["clue"] == []
    assert mirror.is_solved(mechanism["params"], mechanism["answer"])
    assert mirror.solution_count(mechanism["params"], 3) == 1

    # Every non-mirror mechanism gets a transformed clue, not the answer itself.
    for template_id in ("tool_room_v1", "tide_room_v1", "power_room_v1", "signal_room_v1"):
        script = valid_script(container, template_id=template_id)
        for item in script["mechanisms"]:
            if item["type"] == "mirror_light":
                continue
            if (
                (template_id == "signal_room_v1" and item["id"] == "code")
                or (template_id == "tool_room_v1" and item["id"] == "breaker")
            ):
                # The parallel clue chain moves this mechanism's derived lines
                # into two collected clue cards.
                assert item["clue"] == []
                continue
            assert item["clue"], (template_id, item["id"])
            joined = "".join(item["answer"])
            assert all(joined not in line for line in item["clue"])

    switch = valid_script(container, template_id="tool_room_v1")["mechanisms"][0]
    assert switch["type"] == "switch_sequence"
    tool = valid_script(container, template_id="tool_room_v1")
    clue_texts = [item["text"] for item in tool["clues"]]
    assert any("闸旁图例" in line for line in clue_texts)
    assert any("刻痕顺序" in line for line in clue_texts)

    slider = valid_script(container, template_id="tide_room_v1")["mechanisms"][0]
    assert slider["type"] == "slider"
    assert any("最小值" in line or "最大值" in line for line in slider["clue"])


def test_signal_room_parallel_clue_cards_feed_the_symbol_lock(client):
    container = container_of(client)
    script = valid_script(container, template_id="signal_room_v1", tier=4, cycle=3)
    report = validate.validate_scene_script(script)
    assert report.ok, report.errors

    clues = {item["id"]: item for item in script["clues"]}
    assert set(clues) == {"clue_code_legend", "clue_code_order"}
    assert clues["clue_code_legend"]["title"] == "符号盘图例"
    assert clues["clue_code_legend"]["source"] == "值班守则"
    assert clues["clue_code_order"]["title"] == "刻痕顺序"
    assert clues["clue_code_order"]["source"] == "航海日志残页"
    assert clues["clue_code_legend"]["mechanism_id"] == "code"
    assert clues["clue_code_order"]["mechanism_id"] == "code"

    hotspot_clues = {}
    for room in script["rooms"]:
        for hotspot in room["hotspots"]:
            for effect in hotspot.get("effects") or []:
                if effect.get("op") == "add_clue":
                    hotspot_clues[effect["clue"]] = hotspot["id"]
    assert hotspot_clues["clue_code_legend"] == "duty_rules"
    assert hotspot_clues["clue_code_order"] == "torn_log"

    code = next(item for item in script["mechanisms"] if item["id"] == "code")
    assert code["clue"] == []
    assert code["type"] == "symbol_lock"
    for clue in clues.values():
        assert clue["text"]
        assert "".join(code["answer"]) not in clue["text"]

    report = container.nightgen.generate_batch(
        template_id="signal_room_v1", tier=4, cycle=3, count=1, force_offline=True
    )
    assert report["errors"] == []
    assert report["generated"][0]["clue_ids"] == ["clue_code_legend", "clue_code_order"]


def test_tool_room_parallel_clue_cards_feed_the_switch_lock(client):
    container = container_of(client)
    script = valid_script(container, template_id="tool_room_v1", tier=1, cycle=1)
    report = validate.validate_scene_script(script)
    assert report.ok, report.errors

    clues = {item["id"]: item for item in script["clues"]}
    assert set(clues) == {"clue_breaker_legend", "clue_breaker_order"}
    assert clues["clue_breaker_legend"]["source"] == "工作台接线图"
    assert clues["clue_breaker_order"]["source"] == "墙角刻痕"
    assert clues["clue_breaker_legend"]["mechanism_id"] == "breaker"
    assert clues["clue_breaker_order"]["mechanism_id"] == "breaker"

    hotspot_clues = {}
    for room in script["rooms"]:
        for hotspot in room["hotspots"]:
            for effect in hotspot.get("effects") or []:
                if effect.get("op") == "add_clue":
                    hotspot_clues[effect["clue"]] = hotspot["id"]
    assert hotspot_clues["clue_breaker_legend"] == "workbench"
    assert hotspot_clues["clue_breaker_order"] == "scar"

    breaker = next(item for item in script["mechanisms"] if item["id"] == "breaker")
    assert breaker["clue"] == []


def test_lighthouse_layout_bank_selects_by_tier_and_selector(client):
    container = container_of(client)
    template = container.nightgen.template("lighthouse_hall_v1")
    bank = template["mechanism_slots"][0]["layout_bank"]
    assert bank["selector_ref"] == "numbers.mirror_layout"

    expected_mirrors = {1: 3, 2: 4, 3: 5}
    for tier in (1, 2, 3):
        group = bank["tiers"][str(tier)]
        assert len(group) == 4
        signatures = set()
        for entry in group:
            assert mirror.validate_params(entry["params"], entry["answer"]) == []
            assert len(entry["params"]["mirrors"]) == expected_mirrors[tier]
            signature = (
                entry["params"]["target"]["row"],
                entry["params"]["target"]["col"],
                tuple((m["row"], m["col"]) for m in entry["params"]["mirrors"]),
                tuple(entry["answer"]),
            )
            signatures.add(signature)
        assert len(signatures) == 4

        for selector in range(4):
            fills = templates.default_fills(template, 0)
            fills["numbers"]["mirror_layout"] = selector
            script = compose.compose_script(template, fills, tier=tier, cycle=1, source="template")
            mechanism = script["mechanisms"][0]
            assert len(mechanism["params"]["mirrors"]) == expected_mirrors[tier]
            assert validate.validate_scene_script(script).ok, (tier, selector)
            assert mechanism["answer"] == group[selector]["answer"]

        # A selector outside the current group wraps deterministically.
        fills = templates.default_fills(template, 0)
        fills["numbers"]["mirror_layout"] = 4
        wrapped = compose.compose_script(template, fills, tier=1, cycle=1, source="template")
        assert wrapped["mechanisms"][0]["answer"] == bank["tiers"]["1"][0]["answer"]


def test_generate_batch_auto_fills_the_tier_layout_bank(client):
    container = container_of(client)
    report = container.nightgen.generate_batch(
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=1, force_offline=True
    )
    assert report["errors"] == []
    assert report["requested"] == 4
    assert report["ok"] == 4
    assert {item["layout_ids"][0] for item in report["generated"]} == {
        "t1_a", "t1_b", "t1_c", "t1_d"
    }

    signatures = set()
    for item in report["generated"]:
        doc = container.store.get("night_scripts", item["script_id"])
        assert doc is not None
        mechanism = doc["script"]["mechanisms"][0]
        assert len(mechanism["params"]["mirrors"]) == 3
        signatures.add(
            (
                mechanism["params"]["target"]["row"],
                mechanism["params"]["target"]["col"],
                tuple((m["row"], m["col"]) for m in mechanism["params"]["mirrors"]),
                tuple(mechanism["answer"]),
            )
        )
    assert len(signatures) == 4


def test_generated_pool_never_repeats_a_script_across_run_days(client, unity_headers):
    container = container_of(client)
    report = container.nightgen.generate_batch(count=1, force_offline=True)
    assert report["errors"] == []
    assert report["ok"] == 57

    run = client.post("/v1/runs", headers=unity_headers, json={"player_id": "daily-variety"})
    assert run.status_code == 201
    run_id = run.json()["run_id"]
    metrics = {
        "duration_seconds": 100,
        "puzzle_total": 1,
        "puzzle_solved": 1,
        "hint_levels_used": 0,
        "wrong_attempts": 0,
        "item_interactions": 3,
        "investigations_total": 2,
        "investigations_done": 2,
        "abandoned": False,
    }
    script_ids: list[str] = []
    template_ids: list[str] = []
    for day in range(1, 16):
        payload = client.get(f"/v1/runs/{run_id}/days/{day}", headers=unity_headers)
        assert payload.status_code == 200, payload.text
        script = payload.json()["script"]
        script_ids.append(script["script_id"])
        template_ids.append(script["template_id"])
        done = client.post(
            f"/v1/runs/{run_id}/days/{day}/complete",
            headers=unity_headers,
            json={"metrics": metrics, "survey": "ok"},
        )
        assert done.status_code == 200, done.text

    assert len(set(script_ids)) == len(script_ids)
    assert len(set(template_ids)) >= 3


def test_generated_pool_has_no_orphan_or_unused_clue_cards(client):
    container = container_of(client)
    report = container.nightgen.generate_batch(count=1, force_offline=True)
    assert report["errors"] == []

    for item in report["generated"]:
        doc = container.store.get("night_scripts", item["script_id"])
        script = doc["script"]
        mechanisms = {m["id"]: m for m in script["mechanisms"]}
        clue_ids = {c["id"] for c in script["clues"]}
        delivered = set()
        for room in script["rooms"]:
            for hotspot in room["hotspots"]:
                for effect in hotspot.get("effects") or []:
                    if effect.get("op") == "add_clue":
                        delivered.add(effect["clue"])
        assert delivered == clue_ids, (item["script_id"], clue_ids, delivered)
        for clue in script["clues"]:
            mechanism = mechanisms.get(clue.get("mechanism_id"))
            assert mechanism is not None, (item["script_id"], clue["id"])
            assert not mechanism.get("clue"), (
                item["script_id"], clue["id"], mechanism["id"]
            )
        assert validate.validate_scene_script(script).ok, item["script_id"]


def test_unlinked_or_uncollected_clue_cards_are_rejected(client):
    container = container_of(client)
    original = valid_script(container, template_id="tool_room_v1", tier=1, cycle=1)

    uncollected = copy.deepcopy(original)
    for room in uncollected["rooms"]:
        for hotspot in room["hotspots"]:
            if hotspot["id"] == "workbench":
                hotspot["effects"] = [
                    effect
                    for effect in hotspot["effects"]
                    if effect.get("op") != "add_clue"
                ]
    report = validate.validate_scene_script(uncollected)
    assert not report.ok
    assert any("never collected by add_clue" in error for error in report.errors)

    unlinked = copy.deepcopy(original)
    unlinked["clues"][0].pop("mechanism_id")
    report = validate.validate_scene_script(unlinked)
    assert not report.ok
    assert any("needs mechanism_id" in error for error in report.errors)

    duplicated = copy.deepcopy(original)
    duplicated["mechanisms"][0]["clue"] = ["不应同时出现的面板线索"]
    report = validate.validate_scene_script(duplicated)
    assert not report.ok
    assert any("both clue cards and inline clue text" in error for error in report.errors)


def test_api_generates_a_fresh_script_for_each_run_day(settings):
    generated_settings = replace(settings, generate_daily_scripts=True)
    app = create_app(generated_settings)
    with TestClient(app) as client:
        keys = json.loads(
            (settings.data_dir / "issued_keys.json").read_text(encoding="utf-8")
        )
        headers = {"X-API-Key": keys["unity-client"]}
        run = client.post("/v1/runs", headers=headers, json={"player_id": "on-demand"})
        assert run.status_code == 201
        run_id = run.json()["run_id"]
        metrics = {
            "duration_seconds": 100,
            "puzzle_total": 1,
            "puzzle_solved": 1,
            "hint_levels_used": 0,
            "wrong_attempts": 0,
            "item_interactions": 3,
            "investigations_total": 2,
            "investigations_done": 2,
            "abandoned": False,
        }
        script_ids: list[str] = []
        template_ids: list[str] = []
        for day in range(1, 6):
            payload = client.get(f"/v1/runs/{run_id}/days/{day}", headers=headers)
            assert payload.status_code == 200, payload.text
            script = payload.json()["script"]
            script_ids.append(script["script_id"])
            template_ids.append(script["template_id"])
            done = client.post(
                f"/v1/runs/{run_id}/days/{day}/complete",
                headers=headers,
                json={"metrics": metrics, "survey": "ok"},
            )
            assert done.status_code == 200, done.text

        assert len(set(script_ids)) == 5
        assert len(set(template_ids)) >= 2
        assert all(template_ids[i] != template_ids[i - 1] for i in range(1, len(template_ids)))
        assert container_of(client).store.count("night_scripts") >= 5


def test_narrative_defaults_and_conflicts(client):
    container = container_of(client)
    report = container.nightgen.generate_fragments(force_offline=True)
    assert report["errors"] == []
    assert report["ok"] == 15
    assert container.store.count("narrative_fragments") == 15
    facts = templates.load_facts()
    slots = {slot["slot"]: slot for slot in container.nightgen.fragments()}
    assert len(slots) == 15

    day1 = slots["frag_night_1"]
    assert not narrative.validate_fragment(day1, "老秦还活着，他就藏在灯塔后面。", facts).ok
    assert not narrative.validate_fragment(day1, "雾港的船头亮起一盏长明灯。", facts).ok
    short = narrative.validate_fragment(day1, "太短了。", facts)
    assert not short.ok and any("too short" in e for e in short.errors)

    future = copy.deepcopy(day1)
    future["facts_refs"] = ["F10"]
    report_future = narrative.validate_fragment(future, day1["default"], facts)
    assert not report_future.ok and any("fact_locked" in e for e in report_future.errors)

    locked_keyword = narrative.validate_fragment(day1, "守夜人要守满三个五天，不能离开小岛半步。", facts)
    assert not locked_keyword.ok and any("fact_leak" in e for e in locked_keyword.errors)


def test_generated_scripts_can_drive_m3_run(client, unity_headers):
    container = container_of(client)
    report = container.nightgen.generate_batch(
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=2, force_offline=True,
        fill_layout_bank=False,
    )
    assert report["ok"] == 2
    generated_ids = {item["script_id"] for item in report["generated"]}
    run = client.post("/v1/runs", headers=unity_headers, json={"player_id": "m4-run"})
    assert run.status_code == 201
    run_id = run.json()["run_id"]
    payload = client.get(f"/v1/runs/{run_id}/days/1", headers=unity_headers)
    assert payload.status_code == 200
    assert payload.json()["script"]["script_id"] in generated_ids
    metrics = {
        "duration_seconds": 100,
        "puzzle_total": 1,
        "puzzle_solved": 1,
        "hint_levels_used": 0,
        "wrong_attempts": 0,
        "item_interactions": 3,
        "investigations_total": 2,
        "investigations_done": 2,
        "abandoned": False,
    }
    done = client.post(
        f"/v1/runs/{run_id}/days/1/complete",
        headers=unity_headers,
        json={"metrics": metrics, "survey": "ok"},
    )
    assert done.status_code == 200
    assert done.json()["day_result"]["score"] == 100.0


def test_m5_content_pack_files_exist_and_load(client):
    content = Path(REPO_ROOT) / "content"
    for name in (
        "story-bible.md",
        "fragments.json",
        "endings.json",
        "difficulty.md",
        "mechanism-library.md",
        "playtest-plan.md",
        "facts.json",
    ):
        path = content / name
        assert path.is_file() and path.stat().st_size > 100, name
    assert len(list((content / "templates").glob("*.json"))) == 6
    endings = templates.load_endings_content()
    assert set(endings) == {"end_1", "end_2", "end_3", "end_4"}
    assert all(e.get("title") and e.get("text") for e in endings.values())
    facts = templates.load_facts()
    assert set(facts) == {f"F{i:02d}" for i in range(1, 11)}
    fragments = templates.load_content_json("fragments.json")["fragments"]
    assert sorted(int(f["day"]) for f in fragments) == list(range(1, 16))
    assert all(f["facts_refs"] for f in fragments)
