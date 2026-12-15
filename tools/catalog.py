"""Build a compact CN facts snapshot. Run with Python 3.11 or newer."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import re
from urllib.request import Request, urlopen

EXCEL = "https://raw.githubusercontent.com/Kengxxiao/ArknightsGameData/master/zh_CN/gamedata/excel/"
PENGUIN = "https://penguin-stats.io/PenguinStats/api/v2/"
PROFESSION = dict(PIONEER="先锋", WARRIOR="近卫", TANK="重装", SNIPER="狙击",
                  CASTER="术师", MEDIC="医疗", SUPPORT="辅助", SPECIAL="特种")
DAYS = {"LS": "1234567", "CE": "2467", "AP": "1467", "SK": "1356", "CA": "2357",
        "PR-A": "1457", "PR-B": "1256", "PR-C": "3467", "PR-D": "2367"}
SUPPLY = {"CE-5", "CE-6", "LS-5", "LS-6", "CA-5", "AP-5", "SK-5"}
SUPPLY.update(f"PR-{group}-{level}" for group in "ABCD" for level in [1, 2])


def reward_bounds(stage, table, used):
    """Single-run checks are independent of the matrix sample threshold."""
    code, ap = stage["code"], stage["apCost"]
    if table["code"] != code or table["apCost"] != ap or not table["canBattleReplay"]:
        raise ValueError(f"Stage and CN data disagree for {code}")
    limits = {x["itemId"]: x["bounds"] for x in stage["dropInfos"]
              if x.get("itemId") in used and x["dropType"] in {"NORMAL_DROP", "EXTRA_DROP", "SPECIAL_DROP"}}
    regular = {x["id"] for x in table["stageDropInfo"]["displayDetailRewards"]
               if x["dropType"] == "NORMAL" and x["occPercent"] == "ALWAYS"}
    # Three-star LMD is the base reward plus any fixed map-specific reward.
    # See data/README.md for the exceptional maps and shop voucher sources.
    base = table["goldGain"]
    if code in {"CE-5", "CE-6"}:
        lmd = {"CE-5": 7500, "CE-6": 10000}[code]
    elif "4001" in regular:
        lmd = {0: {6: 660, 9: 1020, 12: 1500, 15: 2040, 18: 2700, 21: 3480}, 180: {18: 1216}}[base][ap]
    else:
        if base != ap * 10:
            raise ValueError(f"Unexpected LMD reward for {code}")
        lmd = base * 12 // 10
    limits["4001"] = dict(lower=lmd, upper=lmd)
    if code == "AP-5":
        limits["4006"] = dict(lower=20, upper=22)
    if code == "SK-5":
        limits["3401"] = dict(lower=10, upper=10)
    if not regular.issubset(limits):
        raise ValueError(f"Missing fixed drops for {code}: {regular - limits.keys()}")
    return dict(sorted(limits.items()))


def costs(rows):
    out = {}
    for row in rows or []:
        key = row["id"]
        out[key] = out.get(key, 0) + row["count"]
    return out


def generate(cache: Path, target: Path, refresh: bool):
    inputs = {}

    def read(name, url=None):
        path = cache / (name + ".json")
        url = url or EXCEL + path.name
        if refresh or not path.exists():
            request = Request(url, headers={"User-Agent": "ArkRelay/0.2 (github.com/xiaowang52421/ArkRelay)"})
            with urlopen(request, timeout=150) as response:
                payload = response.read()
            json.loads(payload)
            path.write_bytes(payload)
        data = path.read_bytes()
        inputs[name] = {"source": url, "sha256": hashlib.sha256(data).hexdigest()}
        return json.loads(data)

    constants = read("gamedata_const")
    characters = read("character_table")
    skill_table = read("skill_table")
    equipment = read("uniequip_table")
    buildings = read("building_data")
    items = read("item_table")["items"]
    stage_table = read("stage_table")["stages"]
    matrix = read("matrix", PENGUIN + "result/matrix?server=CN")["matrix"]
    stages = read("penguin_stages", PENGUIN + "stages?server=CN")
    operators = {}
    used = {"2001", "2002", "2003", "2004", "3003", "3112", "3113", "3114", "3401", "4001", "4006", "32001"}
    for key, char in sorted(characters.items()):
        if not key.startswith("char_") or char["isNotObtainable"]:
            continue
        rarity = int(char["rarity"].split("_")[1])
        promotions = []
        for i, phase in enumerate(char["phases"][1:]):
            expense = costs(phase["evolveCost"])
            expense["4001"] = constants["evolveGoldCost"][rarity - 1][i]
            promotions.append(expense)
        upgrades = [costs(row["lvlUpCost"]) for row in char["allSkillLvlup"]]
        skills = []
        for entry in char["skills"]:
            skill = skill_table[entry["skillId"]]
            mastery = [costs(x["levelUpCost"]) for x in entry["levelUpCostCond"]]
            skills.append(dict(name=skill["levels"][0]["name"], costs=mastery))
        modules = []
        for equip_id in equipment["charEquip"].get(key, []):
            equip = equipment["equipDict"][equip_id]
            if not equip["itemCost"] or equip["tmplId"]:
                continue
            levels = [costs(v) for _, v in sorted(equip["itemCost"].items())]
            modules.append(dict(id=equip_id, name=equip["uniEquipName"], level=equip["unlockLevel"], costs=levels))
        for expense in promotions + upgrades + [c for s in skills + modules for c in s["costs"]]:
            used.update(expense)
        branch = equipment["subProfDict"][char["subProfessionId"]]["subProfessionName"]
        position = {"RANGED": "远程位", "MELEE": "近战位"}[char["position"]]
        operators[key] = dict(name=char["name"], rarity=rarity, job=PROFESSION[char["profession"]],
                              branch=branch, position=position, tags=[tag for tag in char["tagList"] or [] if tag],
                              caps=[p["maxLevel"] for p in char["phases"]],
                              promotions=promotions, upgrades=upgrades, skills=skills, modules=modules)
    recipes = {}
    # Chip conversions in the workshop are reversible at a loss. Never consume
    # one operator's chips to make another's. Dualchips come from the factory.
    for room, types in [("workshop", {"F_EVOLVE", "F_SKILL"}), ("manufact", {"F_ASC"})]:
        for recipe in buildings[room + "Formulas"].values():
            if recipe["formulaType"] not in types:
                continue
            key = recipe["itemId"]
            if key in recipes or recipe["count"] != 1:
                raise ValueError(f"Unexpected recipe for {key}")
            parts = costs(recipe["costs"])
            used.update(parts)
            used.add(key)
            recipes[key] = dict(parts=parts, lmd=recipe.get("goldCost", 0),
                                room="加工站" if room == "workshop" else "制造站")
    catalog = dict(operators=operators, recipes=recipes,
                   items={k: items[k]["name"] for k in sorted(used)},
                   experience=constants["characterExpMap"], upgradeLmd=constants["characterUpgradeCostMap"])
    rates = {}
    for row in matrix:
        if row["itemId"] not in used or row["times"] < 100 or row["quantity"] <= 0 or row["end"] is not None:
            continue
        rates.setdefault(row["stageId"], {})[row["itemId"]] = [row["quantity"], row["times"]]
    route = {}
    for stage in stages:
        key, code = stage["stageId"], stage["code"]
        if not stage["existence"]["CN"]["exist"] or stage["apCost"] <= 0:
            continue
        regular = key.startswith(("main_", "sub_")) and "#" not in key and re.fullmatch(r"[A-Z]{0,3}\d{1,2}-\d{1,2}", code)
        if not regular and code not in SUPPLY:
            continue
        if code in route:
            raise ValueError(f"Ambiguous stage {code}")
        route[code] = dict(id=key, ap=stage["apCost"], days="1234567" if regular else DAYS[code.rsplit("-", 1)[0]],
                           yields=dict(sorted(rates.get(key, {}).items())),
                           bounds=reward_bounds(stage, stage_table[key], used))
    if len(operators) < 400 or not SUPPLY.issubset(route) or "30012" not in route["1-7"]["yields"]:
        raise ValueError("Incomplete CN snapshot")
    meta = dict(date=datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=8))).date().isoformat(),
                inputs=inputs, attribution="关卡掉落统计来自企鹅物流数据统计（penguin-stats.io），CC BY-NC 4.0")
    for name, value in [("catalog", catalog), ("stages", dict(sorted(route.items()))), ("sources", meta)]:
        (target / (name + ".json")).write_text(
            json.dumps(value, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(operators)} operators, {len(recipes)} recipes, {len(route)} stages, {len(used)} items")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--cache", type=Path, default=Path(".local/cn"))
    parser.add_argument("--refresh", action="store_true")
    args = parser.parse_args()
    output = Path(__file__).resolve().parents[1] / "data"
    output.mkdir(exist_ok=True)
    args.cache.mkdir(parents=True, exist_ok=True)
    generate(args.cache, output, args.refresh)
