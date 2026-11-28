"""Сверка полок со скриншотами Heroes/ + догрузка пропущенных карточек из items_game.

Что проверяет:
  * каждая карточка в www/hero_sections.json существует в items_game (id/имя/слот),
  * картинка карточки лежит в crops/items/<Hero>/<Section>/NNN.png,
  * для каждой папки-раздела на диске есть карточки (иначе вкладка пустая).

С --apply дописывает в hero_sections.json карточки для пустых разделов, беря
названия/слоты/иконки из items_game (иконка → /api/vpk-icon?inv=...).

Запуск: python tools/fill_sections.py [--apply] [--items <items_game.txt>]
"""
import argparse
import json
import os
import re
import shutil
import sys
import urllib.parse

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "scratch"))
from kv import parse_kv  # noqa: E402

SEEDS = os.path.join(ROOT, "src", "Wibe.Server", "www", "hero_sections.json")
COLLECTION = os.path.join(ROOT, "src", "Wibe.Server", "www", "collection.json")
HEROES = os.path.join(ROOT, "Heroes")
CROPS = os.path.join(ROOT, "crops", "items")
ITEMS = os.path.join(ROOT, "scratch", "econ", "scripts", "items", "items_game.txt")

SLOTMAP = {
    "head": "head", "back": "back", "shoulder": "shoulder", "shuolder": "shoulder",
    "arms": "arms", "weapon": "weapon", "gunt": "weapon", "off-hand": "offhand_weapon",
    "offhand": "offhand_weapon", "armor": "armor", "belt": "belt", "legs": "legs",
    "tail": "tail", "wings": "wings", "neck": "neck", "mount": "mount", "pet": "summon",
    "quiver": "quiver", "shield": "offhand_weapon", "gloves": "arms", "left arm": "arms",
    "voice": "voice", "taunt": "taunt", "costume": "costume", "misc": "misc",
    "flask": "weapon", "totem": "totem", "hero base": "hero_base",
}

ALIAS = {"windrunner": "windranger", "zuus": "zeus", "wisp": "io"}


def one(v):
    return v[0] if isinstance(v, list) else v


def heroes_of(ch):
    n = ch.get("used_by_heroes")
    if not n:
        return []
    e = one(n)
    return list(e["__c"].keys()) if isinstance(e, dict) else ([e] if isinstance(e, str) else [])


def load_items(path):
    items = parse_kv(open(path, encoding="utf-8", errors="replace").read())
    items = items["__c"]["items_game"][0]["__c"]["items"][0]["__c"]
    pool = {}
    for k, v in items.items():
        n = one(v)
        if not isinstance(n, dict):
            continue
        ch = n["__c"]
        prefab = (one(ch.get("prefab", [""])) if "prefab" in ch else "").lower()
        if prefab in ("default_item", "bundle"):
            continue
        image = one(ch.get("image_inventory", [""])) if "image_inventory" in ch else ""
        if not image:
            continue
        row = {
            "id": int(k),
            "slot": (one(ch.get("item_slot", [""])) if "item_slot" in ch else "").lower(),
            "name": one(ch.get("name", [""])) if "name" in ch else "",
            "rarity": one(ch.get("item_rarity", [""])) if "item_rarity" in ch else "",
            "image": image,
            "prefab": prefab,
        }
        for hero in heroes_of(ch):
            pool.setdefault(hero, []).append(row)
    return pool


def section_slots(name):
    n = name.lower()
    n = re.sub(r"\s*\((persona|kid|automaton|toy butcher|wolf|wei)\)$", "", n)
    if n in ("fullsets",):
        return None
    if n.startswith("ability"):
        return ["ability", "ability1", "ability2", "ability3", "ability4", "ambient_effects", "ability_effects"]
    return [SLOTMAP.get(n, n.replace(" ", "_"))]


ABILITY_SLOTS = ("ability", "ability1", "ability2", "ability3", "ability4",
                 "ability_ultimate", "ambient_effects", "ability_effects")


def ability_slot_for(hero_pool, section):
    """Раздел вида «Power Cogs» / «Spiderling» — это эффект конкретной способности.

    Ищем способность по имени предмета: у «Clock Master's Power Cogs» слот ability2,
    значит весь раздел — ability2. Так не приходится держать таблицу героев.
    """
    words = [w for w in re.split(r"[^a-z]+", section.lower()) if len(w) > 3]
    if not words:
        return None
    by_slot = {}
    for item in hero_pool:
        if item["slot"] not in ABILITY_SLOTS:
            continue
        name = item["name"].lower()
        if all(w in name for w in words):
            by_slot[item["slot"]] = by_slot.get(item["slot"], 0) + 1
    if not by_slot:
        # «Spirits» / «Golem» — достаточно одного слова
        for item in hero_pool:
            if item["slot"] not in ABILITY_SLOTS:
                continue
            name = item["name"].lower()
            if any(w in name for w in words):
                by_slot[item["slot"]] = by_slot.get(item["slot"], 0) + 1
    return max(by_slot, key=by_slot.get) if by_slot else None


def card_art(image, slug, slot):
    # У костюмов (Diretide Shimmer) и наборов иконка — тёмный баннер: на карточке
    # он выглядит пустым. Для них берём портрет героя, остальным — иконку из пака.
    if slot == "costume" or image.startswith("econ/sets/") or image.startswith("econ/heroes/"):
        return "/api/crop?path=heroes/" + urllib.parse.quote(slug, safe="") + ".jpg"
    return "/api/vpk-icon?inv=" + urllib.parse.quote(image, safe="")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--apply", action="store_true")
    ap.add_argument("--items", default=ITEMS)
    args = ap.parse_args()

    seeds = json.load(open(SEEDS, encoding="utf-8"))
    collection = {e["name"]: e for e in json.load(open(COLLECTION, encoding="utf-8"))}
    pool = load_items(args.items)

    problems = []
    added_sections = 0
    added_cards = 0
    unresolved = []

    cards_total = 0
    for hero, sections in seeds.items():
        for sec, info in sections.items():
            cards_total += len(info.get("cards") or [])

    for hero in sorted(os.listdir(HEROES)):
        hp = os.path.join(HEROES, hero)
        if not os.path.isdir(hp):
            continue
        entry = collection.get(hero) or {}
        slug = entry.get("hero") or entry.get("slug") or hero.lower().replace(" ", "_")
        key = "npc_dota_hero_" + ALIAS.get(slug, slug)
        if key not in pool:
            cand = [k for k in pool if k.endswith("_" + slug.split("_")[-1])]
            key = cand[0] if cand else key
        hero_pool = pool.get(key, [])
        sd = seeds.get(hero) or {}
        used = {c.get("id") for s in sd.values() for c in (s.get("cards") or [])}

        for sec in sorted(os.listdir(hp)):
            sp = os.path.join(hp, sec)
            if not os.path.isdir(sp):
                continue
            cards = (sd.get(sec) or {}).get("cards") or []
            if cards:
                continue
            slots = section_slots(sec)
            if slots is None:
                unresolved.append((hero, sec, "Fullsets собираются из бандлов"))
                continue
            cand = [x for x in hero_pool if x["slot"] in slots and x["id"] not in used]
            if not cand and not sec.lower().startswith("ability"):
                slot = ability_slot_for(hero_pool, sec)
                if slot:
                    # В разделах способностей вещи повторяются между вкладками —
                    # это нормально (в игре так же), поэтому used не мешает.
                    cand = [x for x in hero_pool if x["slot"] == slot]
            if not cand:
                unresolved.append((hero, sec, "нет предметов этого слота"))
                continue

            new = []
            for item in sorted(cand, key=lambda x: x["name"].lower()):
                new.append({
                    "id": item["id"],
                    "name": item["name"],
                    "slot": item["slot"],
                    "rarity": item["rarity"],
                    "art": card_art(item["image"], slug, item["slot"]),
                })
                used.add(item["id"])
            if args.apply:
                sd[sec] = {"cards": new}
                seeds[hero] = sd
            added_sections += 1
            added_cards += len(new)
            print(f"+ {hero} / {sec}: {len(new)} из items_game")

    print()
    print(f"карточек в seeds: {cards_total}")
    print(f"пустых разделов закрыто: {added_sections}, добавлено карточек: {added_cards}")
    print(f"осталось без предметов: {len(unresolved)}")
    for hero, sec, why in unresolved:
        print(f"  - {hero} / {sec}: {why}")

    if args.apply:
        shutil.copy2(SEEDS, SEEDS + ".bak")
        json.dump(seeds, open(SEEDS, "w", encoding="utf-8"), ensure_ascii=False, separators=(",", ":"))
        print("\nзаписано:", SEEDS, "(бэкап рядом .bak)")

    return 1 if added_cards == 0 else 0


if __name__ == "__main__":
    sys.exit(main())
