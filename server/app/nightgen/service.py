"""Night generation service: fills -> compose -> validate -> M3 import."""

from __future__ import annotations

import hashlib
import json
import logging
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

from ..config import REPO_ROOT, Settings
from ..llm import LLMGateway
from ..puzzle_bank import PuzzleBank
from ..runs.service import RunService
from ..storage import Store
from ..utils import utcnow
from . import compose, narrative, prompts, templates, validate
from .validate import ValidationReport

log = logging.getLogger("puzzleforge.nightgen")


@dataclass
class GeneratedNight:
    script: dict[str, Any]
    fills: dict[str, Any]
    fills_hash: str
    source: str
    model: str | None
    prompt_version: str
    report: ValidationReport = field(default_factory=ValidationReport)


class NightgenService:
    def __init__(
        self,
        settings: Settings,
        store: Store,
        llm: LLMGateway,
        runs: RunService,
        *,
        content_dir: str | Path | None = None,
    ) -> None:
        self._settings = settings
        self._store = store
        self._llm = llm
        self._runs = runs
        self._content_dir = Path(content_dir) if content_dir else REPO_ROOT / "content"
        self._templates: dict[str, dict[str, Any]] | None = None
        self._puzzle_bank: PuzzleBank | None = None

    # --------------------------------------------------------------- templates
    @property
    def templates(self) -> dict[str, dict[str, Any]]:
        if self._templates is None:
            self._templates = templates.load_templates(self._content_dir / "templates")
        return self._templates

    @property
    def puzzle_bank(self) -> PuzzleBank:
        """Lazy puzzle-bank accessor; an empty bank keeps old installs working."""
        if self._puzzle_bank is None:
            path = self._content_dir / "puzzle-bank.json"
            if path.is_file():
                self._puzzle_bank = PuzzleBank(path)
            else:
                self._puzzle_bank = PuzzleBank(
                    path=path,
                    payload={
                        "schema_version": 1,
                        "bank_id": "empty",
                        "display_name": "空谜题库",
                        "target_size": 0,
                        "difficulty_scale": [1, 2, 3, 4, 5, 6],
                        "room_profiles": {},
                        "puzzles": [],
                    },
                )
        return self._puzzle_bank

    def facts(self) -> dict[str, dict[str, Any]]:
        return templates.load_facts(self._content_dir)

    def fragments(self) -> list[dict[str, Any]]:
        payload = templates.load_content_json("fragments.json", self._content_dir)
        return list(payload.get("fragments") or [])

    def template(self, template_id: str) -> dict[str, Any]:
        template = self.templates.get(template_id)
        if not template:
            raise KeyError(f"unknown template: {template_id}")
        return template

    def validate_template(self, template_id: str) -> ValidationReport:
        template = self.template(template_id)
        report = ValidationReport()
        for error in templates.validate_template(template):
            report.error("template", error)
        if report.errors:
            return report
        try:
            tier = int(template["tier_range"][0])
            cycle = int(template["cycle_range"][0])
            fills = templates.default_fills(template, 0)
            fills_report = validate.validate_fills(template, fills)
            report.errors.extend(fills_report.errors)
            report.warnings.extend(fills_report.warnings)
            if fills_report.ok:
                script = compose.compose_script(
                    template, fills, tier=tier, cycle=cycle, source="template"
                )
                scene_report = validate.validate_scene_script(script)
                report.errors.extend(scene_report.errors)
                report.warnings.extend(scene_report.warnings)
                report.stats.update(scene_report.stats)
        except Exception as exc:  # defensive: a malformed template must not crash the app
            report.error("template.compose", f"{type(exc).__name__}: {exc}")
        return report

    # ------------------------------------------------------------------ fills
    def default_fills(self, template: dict[str, Any], variant: int = 0) -> dict[str, Any]:
        return templates.default_fills(template, variant)

    def _produce_fills(
        self,
        template: dict[str, Any],
        variant: int,
        *,
        force_offline: bool = False,
        avoid_script_ids: list[str] | None = None,
    ) -> tuple[dict[str, Any], str, str | None]:
        llm = self._llm
        available = bool(llm is not None and getattr(llm, "available", False) and not force_offline)
        if available:
            facts = self.facts()
            for attempt in range(2):
                system, user = prompts.build_fills_messages(
                    template,
                    facts,
                    avoid_script_ids=avoid_script_ids,
                    variant=variant + attempt,
                )
                try:
                    result = llm.complete_json(
                        system=system,
                        user=user,
                        purpose="nightgen.fills",
                        temperature=0.85,
                        max_tokens=1400,
                    )
                except Exception as exc:  # pragma: no cover - gateway normally catches
                    log.warning("nightgen LLM call raised: %s", exc)
                    result = None
                if result is None:
                    continue
                data = result.data if isinstance(result.data, dict) else {}
                report = validate.validate_fills(template, data)
                if report.ok:
                    return data, "llm", getattr(result, "model", None)
        return templates.default_fills(template, variant), "template", None

    @staticmethod
    def _layout_group_sizes(template: dict[str, Any], tier: int) -> list[int]:
        sizes: list[int] = []
        for slot in template.get("mechanism_slots") or []:
            if not isinstance(slot, dict):
                continue
            bank = slot.get("layout_bank")
            if not isinstance(bank, dict):
                continue
            groups = bank.get("tiers") or {}
            group = groups.get(str(tier)) if isinstance(groups, dict) else None
            if isinstance(group, list) and group:
                sizes.append(len(group))
        return sizes

    @staticmethod
    def _apply_layout_selection(
        template: dict[str, Any],
        tier: int,
        variant: int,
        fills: dict[str, Any],
    ) -> None:
        """Make a batch deterministically walk each tier's layout groups.

        The layout index is structural (not scene prose), so overriding the LLM's
        selector here guarantees that ``count`` variants actually cover the bank
        instead of relying on the model to pick different numbers.
        """
        for slot in template.get("mechanism_slots") or []:
            if not isinstance(slot, dict):
                continue
            bank = slot.get("layout_bank")
            if not isinstance(bank, dict):
                continue
            selector_ref = bank.get("selector_ref")
            groups = bank.get("tiers") or {}
            group = groups.get(str(tier)) if isinstance(groups, dict) else None
            if isinstance(selector_ref, str) and selector_ref and isinstance(group, list) and group:
                templates.set_fill(fills, selector_ref, int(variant) % len(group))

    def _puzzle_overrides(
        self,
        template: dict[str, Any],
        tier: int,
        *,
        seed: str,
        exclude_ids: list[str] | None = None,
    ) -> dict[str, dict[str, Any]]:
        """Draw bank puzzles for a template's mechanism slots.

        Slots that feed parallel clue cards keep their authored mechanism type:
        the card text is derived from that mechanism, so switching to a mirror
        or slider would silently break the card contract. Other slots are free
        to take any mechanism type the room supports, which is how one room can
        receive different puzzle distributions across runs. Every draw is
        exact-tier and falls back to the template's authored puzzle when the
        bank has no suitable entry.
        """
        bank = self.puzzle_bank
        if not bank.puzzles:
            return {}
        room = str((template.get("room") or {}).get("background") or "")
        used = {str(value) for value in (exclude_ids or []) if str(value)}
        clue_card_mechanisms = {
            str(slot.get("from_mechanism"))
            for slot in (template.get("clue_slots") or [])
            if isinstance(slot, dict) and slot.get("from_mechanism")
        }
        overrides: dict[str, dict[str, Any]] = {}
        for slot in template.get("mechanism_slots") or []:
            if not isinstance(slot, dict):
                continue
            slot_id = str(slot.get("slot") or "")
            mech_type = str(slot.get("type") or "")
            if not slot_id or not mech_type:
                continue
            type_locked = slot_id in clue_card_mechanisms or slot.get("show_clue", True) is False
            constrained_type = mech_type if type_locked else None
            try:
                result = bank.draw(
                    player_level=int(tier),
                    room=room or None,
                    mechanism_type=constrained_type,
                    count=1,
                    exclude_ids=sorted(used),
                    seed=f"{seed}:{slot_id}",
                    fallback=False,
                )
            except (KeyError, ValueError):
                continue
            drawn = result.get("puzzles") or []
            if not drawn:
                continue
            entry = drawn[0]
            puzzle_id = str(entry.get("id") or "")
            if puzzle_id:
                used.add(puzzle_id)
            overrides[slot_id] = entry
        return overrides

    def _generate_one(
        self,
        template: dict[str, Any],
        tier: int,
        cycle: int,
        variant: int,
        *,
        day: int | None = None,
        force_offline: bool = False,
        avoid_script_ids: list[str] | None = None,
        use_puzzle_bank: bool = False,
        avoid_puzzle_ids: list[str] | None = None,
    ) -> GeneratedNight:
        if not int(template["tier_range"][0]) <= tier <= int(template["tier_range"][1]):
            raise ValueError(f"tier {tier} is outside template range {template['tier_range']}")
        if not int(template["cycle_range"][0]) <= cycle <= int(template["cycle_range"][1]):
            raise ValueError(f"cycle {cycle} is outside template range {template['cycle_range']}")

        fills, source, model = self._produce_fills(
            template, variant, force_offline=force_offline, avoid_script_ids=avoid_script_ids
        )
        self._apply_layout_selection(template, tier, variant, fills)
        overrides = (
            self._puzzle_overrides(
                template,
                tier,
                seed=f"{template.get('template_id')}:{tier}:{cycle}:{variant}:{day}",
                exclude_ids=avoid_puzzle_ids,
            )
            if use_puzzle_bank
            else {}
        )
        script = compose.compose_script(
            template,
            fills,
            tier=tier,
            cycle=cycle,
            day=day,
            source=source,
            model=model,
            mechanism_overrides=overrides,
        )
        report = validate.validate_scene_script(script)
        if not report.ok and source != "template":
            fills = templates.default_fills(template, variant)
            self._apply_layout_selection(template, tier, variant, fills)
            source, model = "template", None
            script = compose.compose_script(
                template,
                fills,
                tier=tier,
                cycle=cycle,
                day=day,
                source=source,
                model=model,
                mechanism_overrides=overrides,
            )
            report = validate.validate_scene_script(script)
        if not report.ok:
            raise ValueError(f"generated script failed validation: {'; '.join(report.errors)}")
        return GeneratedNight(
            script=script,
            fills=fills,
            fills_hash=templates.fills_hash(fills),
            source=source,
            model=model,
            prompt_version=prompts.PROMPT_VERSION,
            report=report,
        )

    @staticmethod
    def _template_signature(template: dict[str, Any]) -> str:
        types = sorted(
            {
                str(slot.get("type") or "")
                for slot in (template.get("mechanism_slots") or [])
                if isinstance(slot, dict) and slot.get("type")
            }
        )
        return "|".join(types)

    @staticmethod
    def _stable_int(text: str) -> int:
        return int.from_bytes(hashlib.sha256(text.encode("utf-8")).digest()[:4], "big")

    @staticmethod
    def _recency_score(values: list[str], value: str) -> int:
        """Weight recent appearances more heavily; last day weighs most."""
        score = 0
        for index, item in enumerate(values):
            if item == value:
                score += index + 1
        return score

    def generate_for_run(
        self,
        *,
        run_id: str,
        day: int,
        tier: int,
        cycle: int,
        used_script_ids: list[str] | None = None,
        recent_template_ids: list[str] | None = None,
        recent_signatures: list[str] | None = None,
        used_puzzle_ids: list[str] | None = None,
        use_puzzle_bank: bool = True,
        force_offline: bool = False,
    ) -> dict[str, Any] | None:
        """Generate and import one fresh script for a run day.

        The template is chosen by tier/cycle availability and avoids recently
        used templates / mechanism signatures. The variant seed is derived from
        run+day so two runs (or two days) do not produce the same script.
        """
        used_ordered = [str(s) for s in (used_script_ids or []) if s]
        used = set(used_ordered)
        recent_templates = [str(s) for s in (recent_template_ids or [])]
        recent_signatures = [str(s) for s in (recent_signatures or [])]
        candidates: list[tuple[int, int, int, str, dict[str, Any]]] = []
        seed_base = f"{run_id}:{day}:{tier}:{cycle}"
        for template_id, template in self.templates.items():
            if not int(template["tier_range"][0]) <= tier <= int(template["tier_range"][1]):
                continue
            if not int(template["cycle_range"][0]) <= cycle <= int(template["cycle_range"][1]):
                continue
            signature = self._template_signature(template)
            candidates.append(
                (
                    self._recency_score(recent_templates, template_id),
                    self._recency_score(recent_signatures, signature),
                    self._stable_int(seed_base + ":" + template_id),
                    template_id,
                    template,
                )
            )
        candidates.sort(key=lambda item: item[:4])

        for _, _, seed, template_id, template in candidates:
            base_variant = self._stable_int(seed_base + ":" + template_id)
            for attempt in range(4):
                variant = base_variant + attempt * 7919
                try:
                    generated = self._generate_one(
                        template,
                        tier,
                        cycle,
                        variant,
                        day=day,
                        force_offline=force_offline or attempt >= 1,
                        avoid_script_ids=used_ordered,
                        use_puzzle_bank=use_puzzle_bank,
                        avoid_puzzle_ids=used_puzzle_ids,
                    )
                except Exception as exc:  # generation failure must not break a run
                    log.warning("on-demand nightgen failed for %s: %s", template_id, exc)
                    continue
                script_id = generated.script["script_id"]
                if script_id in used:
                    continue
                wrapper = {
                    "script_id": script_id,
                    "template_id": generated.script["template_id"],
                    "tier": tier,
                    "cycle_min": cycle,
                    "cycle_max": cycle,
                    "status": "active",
                    "source": generated.source,
                    "model": generated.model,
                    "prompt_version": generated.prompt_version,
                    "fills_hash": generated.fills_hash,
                    "validation": generated.report.to_dict(),
                    "script": generated.script,
                }
                imported = self._runs.import_night_scripts([wrapper])
                if imported.rejected:
                    log.warning(
                        "on-demand nightgen import rejected for %s: %s",
                        template_id,
                        "; ".join(error.message for error in imported.errors),
                    )
                    continue
                doc = self._store.get("night_scripts", script_id)
                if doc is not None:
                    return doc
        return None

    # --------------------------------------------------------------- batch CLI
    def generate_batch(
        self,
        *,
        template_id: str | None = None,
        tier: int | None = None,
        cycle: int | None = None,
        count: int = 1,
        force_offline: bool = False,
        fill_layout_bank: bool = True,
    ) -> dict[str, Any]:
        selected = [self.template(template_id)] if template_id else list(self.templates.values())
        report: dict[str, Any] = {
            "generated": [],
            "errors": [],
            "requested": 0,
            "ok": 0,
            "llm_calls": 0,
        }
        for template in selected:
            t_lo, t_hi = template["tier_range"]
            c_lo, c_hi = template["cycle_range"]
            tiers = [int(tier)] if tier is not None else list(range(int(t_lo), int(t_hi) + 1))
            cycles = [int(cycle)] if cycle is not None else list(range(int(c_lo), int(c_hi) + 1))
            for t in tiers:
                if not int(t_lo) <= t <= int(t_hi):
                    report["errors"].append(
                        {"template_id": template["template_id"], "tier": t, "error": "tier outside template range"}
                    )
                    continue
                layout_sizes = self._layout_group_sizes(template, t) if fill_layout_bank else []
                effective_count = max(1, int(count))
                if layout_sizes:
                    # One batch should populate every mirror layout for this tier,
                    # even when the caller left the default count at 1.
                    effective_count = max(effective_count, max(layout_sizes))
                for c in cycles:
                    if not int(c_lo) <= c <= int(c_hi):
                        report["errors"].append(
                            {"template_id": template["template_id"], "cycle": c, "error": "cycle outside template range"}
                        )
                        continue
                    report["requested"] += effective_count
                    seen: set[str] = set()
                    produced = 0
                    attempt = 0
                    while produced < effective_count and attempt < effective_count * 8 + 12:
                        variant = attempt
                        attempt += 1
                        try:
                            generated = self._generate_one(
                                template,
                                t,
                                c,
                                variant,
                                force_offline=force_offline,
                                avoid_script_ids=sorted(seen),
                            )
                        except Exception as exc:
                            report["errors"].append(
                                {
                                    "template_id": template["template_id"],
                                    "tier": t,
                                    "cycle": c,
                                    "variant": variant,
                                    "error": str(exc),
                                }
                            )
                            continue
                        script_id = generated.script["script_id"]
                        if script_id in seen:
                            continue
                        seen.add(script_id)
                        wrapper = {
                            "script_id": script_id,
                            "template_id": template["template_id"],
                            "tier": t,
                            "cycle_min": c,
                            "cycle_max": c,
                            "status": "active",
                            "source": generated.source,
                            "model": generated.model,
                            "prompt_version": generated.prompt_version,
                            "fills_hash": generated.fills_hash,
                            "validation": generated.report.to_dict(),
                            "script": generated.script,
                        }
                        imported = self._runs.import_night_scripts([wrapper])
                        if imported.rejected:
                            report["errors"].append(
                                {
                                    "template_id": template["template_id"],
                                    "script_id": script_id,
                                    "error": "; ".join(e.message for e in imported.errors),
                                }
                            )
                            continue
                        produced += 1
                        report["ok"] += 1
                        report["generated"].append(
                            {
                                "template_id": template["template_id"],
                                "tier": t,
                                "cycle": c,
                                "script_id": script_id,
                                "fills_hash": generated.fills_hash,
                                "source": generated.source,
                                "model": generated.model,
                                "hotspot_count": generated.report.stats.get("hotspot_count"),
                                "mechanism_count": generated.report.stats.get("mechanism_count"),
                                "bfs_solved": generated.report.stats.get("bfs_solved"),
                                "bfs_shortest_steps": generated.report.stats.get("bfs_shortest_steps"),
                                "layout_ids": [
                                    str(m.get("layout_id"))
                                    for m in (generated.script.get("mechanisms") or [])
                                    if isinstance(m, dict) and m.get("layout_id")
                                ],
                                "clue_ids": [
                                    str(c.get("id"))
                                    for c in (generated.script.get("clues") or [])
                                    if isinstance(c, dict) and c.get("id")
                                ],
                                "warnings": list(generated.report.warnings),
                            }
                        )
                    if produced < effective_count:
                        report["errors"].append(
                            {
                                "template_id": template["template_id"],
                                "tier": t,
                                "cycle": c,
                                "error": f"only produced {produced}/{effective_count} unique scripts",
                            }
                        )
        report["llm_calls"] = self._store.count(
            "llm_calls", {"purpose": "nightgen.fills"}
        )
        return report

    # ------------------------------------------------------------- fragments
    def generate_fragments(self, *, force_offline: bool = False, variant: int = 0) -> dict[str, Any]:
        facts = self.facts()
        slots = self.fragments()
        report: dict[str, Any] = {"generated": [], "errors": [], "ok": 0}
        now = utcnow()
        for slot in slots:
            if not isinstance(slot, dict) or not slot.get("slot"):
                continue
            slot_id = str(slot["slot"])
            text: str | None = None
            source = "template"
            model: str | None = None
            available = bool(
                self._llm is not None and getattr(self._llm, "available", False) and not force_offline
            )
            if available:
                system, user = prompts.build_fragment_messages(
                    slot,
                    facts,
                    forbidden_terms=list(narrative.TABOO_PHRASES) + list(narrative.TRUE_ENDING_KEYWORDS),
                )
                result = self._llm.complete_json(
                    system=system,
                    user=user,
                    purpose="nightgen.fragment",
                    temperature=0.8,
                    max_tokens=500,
                )
                if result is not None and isinstance(result.data, dict) and isinstance(result.data.get("text"), str):
                    candidate = result.data["text"].strip()
                    check = narrative.validate_fragment(slot, candidate, facts)
                    if check.ok:
                        text = candidate
                        source = "llm"
                        model = getattr(result, "model", None)
            if text is None:
                candidate = narrative.default_fragment_text(slot, variant)
                check = narrative.validate_fragment(slot, candidate, facts)
                if not check.ok:
                    report["errors"].append(
                        {"slot": slot_id, "error": "; ".join(check.errors)}
                    )
                    continue
                text = candidate
            existing = self._store.get("narrative_fragments", slot_id)
            doc = {
                "_id": slot_id,
                "slot": slot_id,
                "day": int(slot.get("day", 1)),
                "cycle": int(slot.get("cycle", 1)),
                "facts_refs": list(slot.get("facts_refs") or []),
                "text_slot": slot.get("text_slot"),
                "text": text,
                "source": source,
                "model": model,
                "created_at": (existing or {}).get("created_at", now),
                "updated_at": now,
            }
            if existing:
                patch = {k: v for k, v in doc.items() if k != "_id"}
                self._store.update("narrative_fragments", slot_id, patch)
            else:
                self._store.insert("narrative_fragments", doc)
            report["generated"].append(
                {
                    "slot": slot_id,
                    "day": doc["day"],
                    "facts_refs": doc["facts_refs"],
                    "source": source,
                    "text": text,
                }
            )
            report["ok"] += 1
        report["llm_calls"] = self._store.count(
            "llm_calls", {"purpose": "nightgen.fragment"}
        )
        return report


def render_nightgen_report(report: dict[str, Any], title: str = "Nightgen report") -> str:
    lines = [f"# {title}", "", f"- requested: {report.get('requested', 0)}"]
    lines.append(f"- generated/ok: {report.get('ok', 0)}")
    lines.append(f"- llm_calls: {report.get('llm_calls', 0)}")
    lines.append(f"- errors: {len(report.get('errors') or [])}")
    lines.append("")
    generated = report.get("generated") or []
    if generated:
        lines.append("| template | tier | cycle | script_id | source | hotspots | mechanisms | layouts | clues | BFS | warnings |")
        lines.append("| --- | ---: | ---: | --- | --- | ---: | ---: | --- | --- | ---: | --- |")
        for item in generated:
            lines.append(
                "| {template_id} | {tier} | {cycle} | `{script_id}` | {source} | {hotspot_count} | "
                "{mechanism_count} | {layouts} | {clues} | {bfs_solved} | {warnings} |".format(
                    template_id=item.get("template_id"),
                    tier=item.get("tier"),
                    cycle=item.get("cycle"),
                    script_id=item.get("script_id"),
                    source=item.get("source"),
                    hotspot_count=item.get("hotspot_count"),
                    mechanism_count=item.get("mechanism_count"),
                    layouts=", ".join(item.get("layout_ids") or []) or "-",
                    clues=", ".join(item.get("clue_ids") or []) or "-",
                    bfs_solved=item.get("bfs_solved"),
                    warnings=", ".join(item.get("warnings") or []) or "-",
                )
            )
    errors = report.get("errors") or []
    if errors:
        lines.append("")
        lines.append("## Errors")
        for err in errors:
            lines.append(f"- `{json.dumps(err, ensure_ascii=False)}`")
    return "\n".join(lines) + "\n"
