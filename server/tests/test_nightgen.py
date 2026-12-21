import copy
import json
from pathlib import Path
from types import SimpleNamespace

from app.config import REPO_ROOT
from app.nightgen import compose, narrative, templates, validate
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
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=1, force_offline=False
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
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=1, force_offline=False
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

    bad_order = copy.deepcopy(fills)
    bad_order["symbols"]["order"] = ["○", "○", "□"]
    report = validate.validate_fills(template, bad_order)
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
    bad_answer["mechanisms"][0]["answer"] = ["x", "○", "□"]
    report = validate.validate_scene_script(bad_answer)
    assert not report.ok and any("mechanism.answer" in e for e in report.errors)

    bad_meta = copy.deepcopy(base)
    bad_meta["meta"]["hotspot_count"] = 999
    report = validate.validate_scene_script(bad_meta)
    assert not report.ok and any("difficulty.hotspot_count" in e for e in report.errors)

    bad_goal = copy.deepcopy(base)
    bad_goal["goals"] = ["nobody_sets_this"]
    report = validate.validate_scene_script(bad_goal)
    assert not report.ok and any("goal.unproducible" in e for e in report.errors)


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
        template_id="lighthouse_hall_v1", tier=1, cycle=1, count=2, force_offline=True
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
