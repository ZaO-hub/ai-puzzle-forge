"""Night generation service: fills -> compose -> validate -> M3 import."""

from __future__ import annotations

import json
import logging
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

from ..config import REPO_ROOT, Settings
from ..llm import LLMGateway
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

    # --------------------------------------------------------------- templates
    @property
    def templates(self) -> dict[str, dict[str, Any]]:
        if self._templates is None:
            self._templates = templates.load_templates(self._content_dir / "templates")
        return self._templates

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
    ) -> GeneratedNight:
        if not int(template["tier_range"][0]) <= tier <= int(template["tier_range"][1]):
            raise ValueError(f"tier {tier} is outside template range {template['tier_range']}")
        if not int(template["cycle_range"][0]) <= cycle <= int(template["cycle_range"][1]):
            raise ValueError(f"cycle {cycle} is outside template range {template['cycle_range']}")

        fills, source, model = self._produce_fills(
            template, variant, force_offline=force_offline, avoid_script_ids=avoid_script_ids
        )
        script = compose.compose_script(
            template,
            fills,
            tier=tier,
            cycle=cycle,
            day=day,
            source=source,
            model=model,
        )
        report = validate.validate_scene_script(script)
        if not report.ok and source != "template":
            fills = templates.default_fills(template, variant)
            source, model = "template", None
            script = compose.compose_script(
                template, fills, tier=tier, cycle=cycle, day=day, source=source, model=model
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

    # --------------------------------------------------------------- batch CLI
    def generate_batch(
        self,
        *,
        template_id: str | None = None,
        tier: int | None = None,
        cycle: int | None = None,
        count: int = 1,
        force_offline: bool = False,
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
                for c in cycles:
                    if not int(c_lo) <= c <= int(c_hi):
                        report["errors"].append(
                            {"template_id": template["template_id"], "cycle": c, "error": "cycle outside template range"}
                        )
                        continue
                    report["requested"] += int(count)
                    seen: set[str] = set()
                    produced = 0
                    attempt = 0
                    while produced < count and attempt < count * 8 + 12:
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
                                "warnings": list(generated.report.warnings),
                            }
                        )
                    if produced < count:
                        report["errors"].append(
                            {
                                "template_id": template["template_id"],
                                "tier": t,
                                "cycle": c,
                                "error": f"only produced {produced}/{count} unique scripts",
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
        lines.append("| template | tier | cycle | script_id | source | hotspots | mechanisms | BFS | warnings |")
        lines.append("| --- | ---: | ---: | --- | --- | ---: | ---: | ---: | --- |")
        for item in generated:
            lines.append(
                "| {template_id} | {tier} | {cycle} | `{script_id}` | {source} | {hotspot_count} | "
                "{mechanism_count} | {bfs_solved} | {warnings} |".format(
                    template_id=item.get("template_id"),
                    tier=item.get("tier"),
                    cycle=item.get("cycle"),
                    script_id=item.get("script_id"),
                    source=item.get("source"),
                    hotspot_count=item.get("hotspot_count"),
                    mechanism_count=item.get("mechanism_count"),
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
