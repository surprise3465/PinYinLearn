from __future__ import annotations

import json
import re
import shutil
import uuid
from datetime import datetime
from pathlib import Path

import jieba

import build_pack as bp

MAX_SOURCE_CHARS = 500
MIN_NEW_WORDS = 5
MAX_SENTENCE_CHARS = 40
MAX_STORY_CHARS = 160
CARD_COUNT = 10

CATEGORIES = {
    "家人", "问候", "感情", "身体", "动作", "动物", "自然",
    "食物", "味道", "颜色", "大小", "形状", "学习", "表达",
    "时间", "季节", "天气", "交通", "地点", "速度", "方向",
    "愿望", "物品", "植物", "其他",
}

STOPWORDS = {
    "我们", "你们", "他们", "她们", "它们", "这个", "那个", "这里", "那里",
    "一个", "一些", "什么", "怎么", "因为", "所以", "但是", "如果", "已经",
    "可以", "就是", "还是", "还有", "没有", "自己", "现在", "时候", "地方",
    "一起", "一样", "这样", "那样", "这些", "那些", "非常", "真的",
}

CJK_RE = re.compile(r"[\u4e00-\u9fff]")
WORD_RE = re.compile(r"^[\u4e00-\u9fff]{2,4}$")
SENTENCE_END_RE = re.compile(r"[。！？!?]$")
CHINESE_NUMBERS = [
    "零", "一", "二", "三", "四", "五", "六", "七", "八", "九",
]


class StudioError(RuntimeError):
    def __init__(self, message: str, code: str = "STUDIO_ERROR", details=None):
        super().__init__(message)
        self.code = code
        self.details = details or []


def chinese_number(number: int) -> str:
    if number <= 0:
        return "零"
    if number < 10:
        return CHINESE_NUMBERS[number]
    if number < 20:
        return "十" + (CHINESE_NUMBERS[number - 10] if number > 10 else "")
    if number < 100:
        tens, ones = divmod(number, 10)
        return CHINESE_NUMBERS[tens] + "十" + (CHINESE_NUMBERS[ones] if ones else "")
    return str(number)


def load_pack_vocabulary(pack_dir: Path) -> dict:
    manifest_path = pack_dir / "pack.json"
    if not manifest_path.exists():
        raise StudioError(f"找不到素材包清单：{manifest_path}", "PACK_NOT_FOUND")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    words: set[str] = set()
    chars: set[str] = set()
    levels = []
    for ref in manifest.get("levels", []):
        level_path = pack_dir / "levels" / f"{ref['levelId']}.json"
        if not level_path.exists():
            continue
        level = json.loads(level_path.read_text(encoding="utf-8"))
        levels.append(level)
        for card in level.get("cards", []):
            word = str(card.get("word", "")).strip()
            char = str(card.get("character", "")).strip()
            if word:
                words.add(word)
            if char:
                chars.add(char)

    max_order = max((int(ref.get("order", 0)) for ref in manifest.get("levels", [])), default=0)
    return {
        "manifest": manifest,
        "levels": levels,
        "words": sorted(words, key=len),
        "chars": sorted(chars),
        "levelCount": len(manifest.get("levels", [])),
        "maxOrder": max_order,
        "nextOrder": max_order + 1,
        "version": int(manifest.get("version", 0)),
    }


def _tokens(text: str) -> list[str]:
    result = []
    for token in jieba.lcut(text):
        token = token.strip()
        if not token or token in STOPWORDS:
            continue
        if not WORD_RE.fullmatch(token):
            continue
        if token not in result:
            result.append(token)
    return result


def analyze_source(
    source_text: str,
    pack_dir: Path,
    max_chars: int = MAX_SOURCE_CHARS,
    min_new_words: int = MIN_NEW_WORDS,
) -> dict:
    source_text = (source_text or "").strip()
    char_count = len(re.sub(r"\s+", "", source_text))
    vocab = load_pack_vocabulary(pack_dir)
    existing_words = set(vocab["words"])
    tokens = _tokens(source_text)
    new_words = [word for word in tokens if word not in existing_words]
    existing_hits = [word for word in tokens if word in existing_words]

    if char_count == 0:
        message = "请先输入一段故事素材。"
    elif char_count > max_chars:
        message = f"素材有 {char_count} 个字符，超过 {max_chars} 个字符上限，请缩短后再生成。"
    elif len(new_words) < min_new_words:
        message = (
            f"素材中只找到 {len(new_words)} 个可用的新词，至少需要 {min_new_words} 个。"
            "可以加入新的动物、地点、物品或动作词。"
        )
    else:
        message = f"素材可用：发现 {len(new_words)} 个新词，可以开始生成关卡。"

    return {
        "charCount": char_count,
        "maxChars": max_chars,
        "minNewWords": min_new_words,
        "newWordCount": len(new_words),
        "newWords": new_words,
        "existingWordCount": len(existing_hits),
        "existingWords": existing_hits,
        "canGenerate": char_count > 0 and char_count <= max_chars and len(new_words) >= min_new_words,
        "message": message,
        "packLevelCount": vocab["levelCount"],
        "packVersion": vocab["version"],
        "existingTargetChars": vocab["chars"],
    }


def normalize_sentences(sentences: list[str]) -> tuple[list[str], list[dict]]:
    errors: list[dict] = []
    if not isinstance(sentences, list) or len(sentences) != 4:
        return [], [{"code": "SENTENCE_COUNT", "message": "故事必须恰好 4 句。"}]

    normalized = []
    for index, sentence in enumerate(sentences, start=1):
        text = (sentence or "").strip()
        if not text:
            errors.append({"code": "SENTENCE_EMPTY", "message": f"第 {index} 句为空。"})
            continue
        if not SENTENCE_END_RE.search(text):
            text += "。"
        chinese_count = len(CJK_RE.findall(text))
        if chinese_count < 3:
            errors.append({"code": "SENTENCE_SHORT", "message": f"第 {index} 句太短，请写出完整句子。"})
        elif chinese_count > MAX_SENTENCE_CHARS:
            errors.append({
                "code": "SENTENCE_LONG",
                "message": f"第 {index} 句有 {chinese_count} 个汉字，最多 {MAX_SENTENCE_CHARS} 个。",
            })
        normalized.append(text)

    total = len(CJK_RE.findall("".join(normalized)))
    if total > MAX_STORY_CHARS:
        errors.append({
            "code": "STORY_LONG",
            "message": f"4 句故事共 {total} 个汉字，最多 {MAX_STORY_CHARS} 个。",
        })
    return normalized, errors


def validate_card_draft(
    draft: dict,
    source_text: str,
    sentences: list[str],
    vocab: dict,
) -> tuple[list[dict], dict]:
    errors: list[dict] = []
    existing_words = set(vocab["words"])
    story = "".join(sentences)

    title_text = str(draft.get("titleText", "")).strip()
    subtitle = str(draft.get("subtitle", "")).strip()
    cards = draft.get("cards")

    if not title_text:
        errors.append({"code": "TITLE_EMPTY", "message": "titleText 不能为空。"})
    elif len(title_text) > 12:
        errors.append({"code": "TITLE_LONG", "message": "titleText 请控制在 12 个汉字以内。"})
    if not subtitle:
        errors.append({"code": "SUBTITLE_EMPTY", "message": "subtitle 不能为空。"})
    elif len(subtitle) > 30:
        errors.append({"code": "SUBTITLE_LONG", "message": "subtitle 请控制在 30 个汉字以内。"})
    if not isinstance(cards, list) or len(cards) != CARD_COUNT:
        errors.append({"code": "CARD_COUNT", "message": f"cards 必须恰好 {CARD_COUNT} 个。"})
        cards = []

    seen_chars: set[str] = set()
    new_words: list[str] = []
    reused_words: list[str] = []
    other_words: list[str] = []

    for index, card in enumerate(cards, start=1):
        if not isinstance(card, dict):
            errors.append({"code": "CARD_INVALID", "message": f"第 {index} 张卡不是对象。"})
            continue
        char = str(card.get("character", "")).strip()
        word = str(card.get("word", "")).strip()
        category = str(card.get("category", "")).strip()

        if not CJK_RE.fullmatch(char):
            errors.append({"code": "CHAR_INVALID", "message": f"第 {index} 张卡的目标字必须是单个汉字。"})
        if char in seen_chars:
            errors.append({"code": "DUP_CHAR", "message": f"目标字“{char}”重复。"})
        seen_chars.add(char)

        if not (2 <= len(word) <= 4) or not all(CJK_RE.match(ch) for ch in word):
            errors.append({"code": "WORD_INVALID", "message": f"“{word}”不是有效的 2~4 字词语。"})
        elif char and char not in word:
            errors.append({"code": "CHAR_NOT_IN_WORD", "message": f"目标字“{char}”不在词语“{word}”中。"})
        elif char and char not in story:
            errors.append({"code": "CHAR_NOT_IN_STORY", "message": f"目标字“{char}”没有出现在 4 句故事中。"})

        if category not in CATEGORIES:
            errors.append({"code": "CATEGORY_INVALID", "message": f"“{category}”不是允许的分类。"})

        if word in existing_words:
            reused_words.append(word)
        elif word in source_text:
            new_words.append(word)
        else:
            other_words.append(word)

    selected_new = sorted(set(new_words))
    if len(selected_new) < MIN_NEW_WORDS:
        errors.append({
            "code": "NEW_WORD_COUNT",
            "message": f"10 张卡里只选到 {len(selected_new)} 个来自素材的新词，至少需要 {MIN_NEW_WORDS} 个。",
        })

    stats = {
        "selectedNewWordCount": len(selected_new),
        "selectedNewWords": selected_new,
        "reusedWordCount": len(set(reused_words)),
        "reusedWords": sorted(set(reused_words)),
        "supplementWords": sorted(set(other_words)),
        "levelNumber": vocab["nextOrder"],
        "levelTitle": f"第{chinese_number(vocab['nextOrder'])}关 · {title_text}" if title_text else "",
        "subtitle": subtitle,
    }
    return errors, stats


def build_level_from_draft(
    draft: dict,
    sentences: list[str],
    level_id: str,
    vocab: dict,
) -> dict:
    title_text = str(draft.get("titleText", "")).strip()
    subtitle = str(draft.get("subtitle", "")).strip() or "家长创作 · 拼音小故事"
    title = f"第{chinese_number(vocab['nextOrder'])}关 · {title_text}"
    level = {
        "title": title,
        "subtitle": subtitle,
        "sentences": sentences,
        "cards": [
            (card["character"], card["word"], card["category"])
            for card in draft["cards"]
        ],
    }
    level_json = bp.build_level(level_id, level)
    level_json["course"] = "pinyin"
    level_json["stage"] = 1
    return level_json


def collect_audio_texts(level_json: dict) -> dict[str, str]:
    texts: dict[str, str] = {}
    for card in level_json["cards"]:
        texts[bp.asset_id(card["word"])] = card["word"]
    for sentence in level_json["intro"]["sentences"]:
        texts[bp.asset_id(sentence["text"])] = sentence["text"]
    full = level_json["intro"]["fullText"]
    texts[bp.asset_id(full)] = full
    return texts


def collect_card_flags(level_json: dict, source_text: str, existing_words: set[str]) -> list[dict]:
    result = []
    for card in level_json["cards"]:
        word = card["word"]
        if word in existing_words:
            tag = "reused"
        elif word in source_text:
            tag = "new"
        else:
            tag = "supplement"
        item = dict(card)
        item["wordTag"] = tag
        result.append(item)
    return result


def write_staging(
    staging_dir: Path,
    level_json: dict,
    asset_catalog: dict,
    result: dict,
) -> None:
    staging_dir.mkdir(parents=True, exist_ok=True)
    (staging_dir / "level.json").write_text(
        json.dumps(level_json, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    (staging_dir / "assets.json").write_text(
        json.dumps(asset_catalog, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    (staging_dir / "result.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def publish_level(staging_dir: Path, pack_dir: Path, assets_dir: Path) -> dict:
    result_path = staging_dir / "result.json"
    level_path = staging_dir / "level.json"
    assets_path = staging_dir / "assets.json"
    if not result_path.exists() or not level_path.exists() or not assets_path.exists():
        raise StudioError("暂存草稿不完整，无法发布。", "STAGING_INCOMPLETE")

    result = json.loads(result_path.read_text(encoding="utf-8"))
    level_json = json.loads(level_path.read_text(encoding="utf-8"))
    staging_assets = json.loads(assets_path.read_text(encoding="utf-8"))

    manifest_path = pack_dir / "pack.json"
    if not manifest_path.exists():
        raise StudioError("找不到默认素材包。", "PACK_NOT_FOUND")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    level_id = level_json["levelId"]
    if any(ref.get("levelId") == level_id for ref in manifest.get("levels", [])):
        raise StudioError("该关卡已发布，请勿重复发布。", "LEVEL_EXISTS")

    referenced = {
        card["audioAssetId"] for card in level_json["cards"]
    } | {
        sentence["audioAssetId"] for sentence in level_json["intro"]["sentences"]
    } | {level_json["intro"]["fullAudioAssetId"]}

    existing_assets = manifest.setdefault("assets", {})
    for asset_id in referenced:
        if asset_id in existing_assets:
            continue
        entry = staging_assets.get(asset_id)
        if not entry:
            raise StudioError(f"缺少音频资产：{asset_id}", "ASSET_MISSING")
        source = staging_dir / "audio" / f"{asset_id}.wav"
        target = assets_dir / f"{asset_id}.wav"
        if not source.exists():
            raise StudioError(f"暂存音频不存在：{source}", "ASSET_MISSING")
        assets_dir.mkdir(parents=True, exist_ok=True)
        if not target.exists():
            shutil.copyfile(source, target)
        existing_assets[asset_id] = entry

    next_order = max((int(ref.get("order", 0)) for ref in manifest.get("levels", [])), default=0) + 1
    level_ref = {
        "levelId": level_id,
        "title": level_json["title"],
        "subtitle": level_json["subtitle"],
        "order": next_order,
        "cardCount": len(level_json["cards"]),
        "course": "pinyin",
        "stage": 1,
    }
    manifest.setdefault("levels", []).append(level_ref)
    manifest["version"] = int(manifest.get("version", 0)) + 1
    manifest["createdAt"] = datetime.now().astimezone().isoformat(timespec="seconds")

    levels_dir = pack_dir / "levels"
    levels_dir.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(level_path, levels_dir / f"{level_id}.json")

    temp_manifest = manifest_path.with_suffix(".json.tmp")
    temp_manifest.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    temp_manifest.replace(manifest_path)

    return {
        "ok": True,
        "packId": manifest["packId"],
        "packVersion": manifest["version"],
        "packLevelCount": len(manifest["levels"]),
        "levelId": level_id,
        "title": level_json["title"],
        "subtitle": level_json["subtitle"],
        "order": next_order,
        "sourceStats": result.get("sourceStats"),
    }
