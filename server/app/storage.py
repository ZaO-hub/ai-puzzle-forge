"""Storage layer.

Two interchangeable backends implement the same tiny document interface:

* ``MemoryStore``  - zero-dependency, used for local demos and unit tests.
* ``MongoStore``   - production backend (PyMongo), same document shape.

Documents are plain ``dict`` objects with a string ``_id``. Filters passed to
``find`` are equality-only; richer querying is done in Python so that both
backends behave identically (documented trade-off, see docs/03).
"""

from __future__ import annotations

import copy
import threading
from typing import Any

from .config import Settings


class Store:
    """Document store interface."""

    backend: str = "abstract"

    def insert(self, collection: str, doc: dict[str, Any]) -> dict[str, Any]:
        raise NotImplementedError

    def get(self, collection: str, doc_id: str) -> dict[str, Any] | None:
        raise NotImplementedError

    def find(
        self,
        collection: str,
        filters: dict[str, Any] | None = None,
        *,
        sort: tuple[str, int] | None = None,
        limit: int | None = None,
        skip: int = 0,
    ) -> list[dict[str, Any]]:
        raise NotImplementedError

    def update(self, collection: str, doc_id: str, patch: dict[str, Any] | None = None,
               *, inc: dict[str, float] | None = None) -> dict[str, Any] | None:
        raise NotImplementedError

    def delete(self, collection: str, doc_id: str) -> bool:
        raise NotImplementedError

    def count(self, collection: str, filters: dict[str, Any] | None = None) -> int:
        raise NotImplementedError

    def ensure_indexes(self) -> None:
        """Create indexes for the production backend (no-op for memory)."""

    def ping(self) -> bool:
        return True

    def close(self) -> None:
        return None


def _matches(doc: dict[str, Any], filters: dict[str, Any] | None) -> bool:
    if not filters:
        return True
    for key, expected in filters.items():
        actual = doc.get(key)
        if isinstance(expected, dict) and "$in" in expected:
            if actual not in expected["$in"]:
                return False
            continue
        if actual != expected:
            return False
    return True


def _sort_docs(docs: list[dict[str, Any]], sort: tuple[str, int] | None) -> list[dict[str, Any]]:
    if not sort:
        return docs
    field, direction = sort
    try:
        return sorted(docs, key=lambda d: (d.get(field) is None, d.get(field)), reverse=direction < 0)
    except TypeError:
        return sorted(docs, key=lambda d: str(d.get(field)), reverse=direction < 0)


class MemoryStore(Store):
    backend = "memory"

    def __init__(self) -> None:
        self._collections: dict[str, dict[str, dict[str, Any]]] = {}
        self._lock = threading.RLock()

    def _coll(self, name: str) -> dict[str, dict[str, Any]]:
        return self._collections.setdefault(name, {})

    def insert(self, collection: str, doc: dict[str, Any]) -> dict[str, Any]:
        with self._lock:
            coll = self._coll(collection)
            doc_id = str(doc["_id"])
            if doc_id in coll:
                raise ValueError(f"duplicate _id {doc_id} in {collection}")
            coll[doc_id] = copy.deepcopy(doc)
            return copy.deepcopy(coll[doc_id])

    def get(self, collection: str, doc_id: str) -> dict[str, Any] | None:
        with self._lock:
            doc = self._coll(collection).get(str(doc_id))
            return copy.deepcopy(doc) if doc else None

    def find(
        self,
        collection: str,
        filters: dict[str, Any] | None = None,
        *,
        sort: tuple[str, int] | None = None,
        limit: int | None = None,
        skip: int = 0,
    ) -> list[dict[str, Any]]:
        with self._lock:
            docs = [copy.deepcopy(d) for d in self._coll(collection).values() if _matches(d, filters)]
        docs = _sort_docs(docs, sort)
        if skip:
            docs = docs[skip:]
        if limit is not None:
            docs = docs[:limit]
        return docs

    def update(self, collection: str, doc_id: str, patch: dict[str, Any] | None = None,
               *, inc: dict[str, float] | None = None) -> dict[str, Any] | None:
        with self._lock:
            coll = self._coll(collection)
            doc = coll.get(str(doc_id))
            if doc is None:
                return None
            if patch:
                doc.update(copy.deepcopy(patch))
            for key, delta in (inc or {}).items():
                doc[key] = doc.get(key, 0) + delta
            return copy.deepcopy(doc)

    def delete(self, collection: str, doc_id: str) -> bool:
        with self._lock:
            return self._coll(collection).pop(str(doc_id), None) is not None

    def count(self, collection: str, filters: dict[str, Any] | None = None) -> int:
        with self._lock:
            return sum(1 for d in self._coll(collection).values() if _matches(d, filters))


class MongoStore(Store):
    backend = "mongo"

    def __init__(self, settings: Settings) -> None:
        from pymongo import MongoClient

        self._client = MongoClient(
            settings.mongodb_uri,
            serverSelectionTimeoutMS=settings.mongodb_timeout_ms,
            uuidRepresentation="standard",
        )
        self._db = self._client[settings.mongodb_db]
        self.database_name = settings.mongodb_db

    def _coll(self, name: str):
        return self._db[name]

    def insert(self, collection: str, doc: dict[str, Any]) -> dict[str, Any]:
        payload = copy.deepcopy(doc)
        payload["_id"] = str(payload["_id"])
        self._coll(collection).insert_one(payload)
        return copy.deepcopy(payload)

    def get(self, collection: str, doc_id: str) -> dict[str, Any] | None:
        doc = self._coll(collection).find_one({"_id": str(doc_id)})
        return copy.deepcopy(doc) if doc else None

    def find(
        self,
        collection: str,
        filters: dict[str, Any] | None = None,
        *,
        sort: tuple[str, int] | None = None,
        limit: int | None = None,
        skip: int = 0,
    ) -> list[dict[str, Any]]:
        cursor = self._coll(collection).find(filters or {})
        if sort:
            cursor = cursor.sort(sort[0], sort[1])
        if skip:
            cursor = cursor.skip(skip)
        if limit is not None:
            cursor = cursor.limit(limit)
        return [copy.deepcopy(doc) for doc in cursor]

    def update(self, collection: str, doc_id: str, patch: dict[str, Any] | None = None,
               *, inc: dict[str, float] | None = None) -> dict[str, Any] | None:
        update: dict[str, Any] = {}
        if patch:
            update["$set"] = copy.deepcopy(patch)
        if inc:
            update["$inc"] = inc
        if not update:
            return self.get(collection, doc_id)
        doc = self._coll(collection).find_one_and_update(
            {"_id": str(doc_id)}, update, return_document=True
        )
        return copy.deepcopy(doc) if doc else None

    def delete(self, collection: str, doc_id: str) -> bool:
        result = self._coll(collection).delete_one({"_id": str(doc_id)})
        return result.deleted_count > 0

    def count(self, collection: str, filters: dict[str, Any] | None = None) -> int:
        return int(self._coll(collection).count_documents(filters or {}))

    def ensure_indexes(self) -> None:
        polls = self._db["puzzles"]
        polls.create_index([("status", 1), ("rating", 1)])
        polls.create_index([("tags", 1)])
        polls.create_index([("created_at", -1)])
        polls.create_index([("type", 1), ("difficulty", 1)])
        self._db["puzzle_stats"].create_index([("puzzle_id", 1)], unique=True)
        self._db["players"].create_index([("updated_at", -1)])
        self._db["sessions"].create_index([("player_id", 1), ("created_at", -1)])
        self._db["attempts"].create_index([("player_id", 1), ("created_at", -1)])
        self._db["attempts"].create_index([("puzzle_id", 1)])
        self._db["events"].create_index([("created_at", -1)])
        self._db["events"].create_index([("name", 1), ("created_at", -1)])
        self._db["events"].create_index([("run_id", 1)])
        self._db["runs"].create_index([("player_id", 1), ("updated_at", -1)])
        self._db["runs"].create_index([("status", 1)])
        self._db["run_days"].create_index([("run_id", 1), ("day", 1)], unique=True)
        self._db["night_scripts"].create_index([("tier", 1), ("status", 1)])
        self._db["api_keys"].create_index([("lookup", 1)], unique=True)
        self._db["llm_calls"].create_index([("created_at", -1)])
        self._db["ratings"].create_index([("puzzle_id", 1)], unique=True)

    def ping(self) -> bool:
        try:
            self._client.admin.command("ping")
            return True
        except Exception:  # pragma: no cover - depends on deployment
            return False

    def close(self) -> None:
        self._client.close()


def build_store(settings: Settings) -> Store:
    if settings.storage == "mongo":
        store = MongoStore(settings)
        store.ensure_indexes()
        return store
    return MemoryStore()
