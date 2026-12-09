"""Build the first-stage picture-book pack: 10 levels x 10 words.

The script writes the pack in the runtime format used by both ends:
  src/PinYinLearn.Server/Content/packs/{packId}/...
  src/PinYinLearn.Server/Content/assets/audio/{assetId}.wav
  src/PinYinLearn.App/Assets/Packs/{packId}/...

Audio assets are content-addressed by text + voice + rate, so repeated words
across levels share one WAV file. Existing matching WAVs are reused.
"""

from __future__ import annotations

import asyncio
import hashlib
import json
import re
import shutil
import subprocess
import sys
from datetime import datetime
from pathlib import Path

import edge_tts
from pypinyin import Style, lazy_pinyin, pinyin

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src" / "PinYinLearn.Parent"
SERVER = ROOT / "src" / "PinYinLearn.Server"
CHILD_RAW = ROOT / "src" / "PinYinLearn.Child" / "Resources" / "Raw" / "packs"
APP_PACKS = APP / "Assets" / "Packs"
SERVER_PACKS = SERVER / "Content" / "packs"
SERVER_ASSETS = SERVER / "Content" / "assets" / "audio"
TMP = ROOT / "tools" / ".tts_tmp"

PACK_ID = "50ae740b-a9c1-44b4-a629-792c55bda268"
PACK_VERSION = 3
PACK_NAME = "拼音小故事"
PACK_DESCRIPTION = "第一阶段 · 10 个连贯小故事 · 100 个常用字词"
VOICE = "zh-CN-XiaoxiaoNeural"
RATE = "-10%"
CONCURRENCY = 3

LEVEL_IDS = [
    "3db5a538-101f-4f70-b97d-a0a8ce659520",
    "13e160dc-5a1a-40c8-aa27-677c3eb6ca15",
    "dd453548-c309-4292-bb67-c190d19b6ab1",
    "a4be6913-6245-4c42-8670-7fdaf4029af8",
    "add14a51-3b75-405a-9c24-eeefd5bf5e41",
    "5ce85d0d-8313-48a4-b981-91bbf0972d67",
    "9b8e3b38-2408-4901-9448-7a678c24d4ba",
    "4318c914-111e-425d-aa7f-ca2821bf07f5",
    "fd2e45ee-a8b6-403a-92c6-5bd04f5cd104",
    "9dbea630-7632-4c50-af97-bea7c76eb64e",
]

LEVELS = [
    {
        "title": "第一关 · 我的家",
        "subtitle": "家人与问候 · 单韵母和四个声调",
        "sentences": [
            "早上，我对爸爸妈妈说：你好。",
            "妈妈抱抱我，亲亲我的脸。",
            "爸爸牵着我的手，我们一起回家。",
            "我们是相亲相爱的一家人。",
        ],
        "cards": [
            ("爸", "爸爸", "家人"),
            ("妈", "妈妈", "家人"),
            ("我", "我们", "家人"),
            ("你", "你好", "问候"),
            ("好", "好看", "问候"),
            ("家", "回家", "家人"),
            ("爱", "可爱", "感情"),
            ("手", "小手", "身体"),
            ("抱", "抱抱", "动作"),
            ("人", "大人", "家人"),
        ],
    },
    {
        "title": "第二关 · 动物朋友",
        "subtitle": "动物朋友 · 常见声母 b p m f d t n l",
        "sentences": [
            "小猫和小狗是好朋友。",
            "小兔和小羊在草地上跑，小熊在旁边看。",
            "小鸟和小鱼也来了。",
            "小马、小牛和小鸭一起唱歌。",
        ],
        "cards": [
            ("猫", "花猫", "动物"),
            ("狗", "小狗", "动物"),
            ("兔", "白兔", "动物"),
            ("羊", "山羊", "动物"),
            ("鸟", "飞鸟", "动物"),
            ("鱼", "金鱼", "动物"),
            ("熊", "小熊", "动物"),
            ("马", "小马", "动物"),
            ("牛", "水牛", "动物"),
            ("鸭", "鸭子", "动物"),
        ],
    },
    {
        "title": "第三关 · 大自然",
        "subtitle": "自然景物 · 复韵母 ai ei ao ou",
        "sentences": [
            "春天来了，天上飘着白云。",
            "小雨落在小草、花朵和树上。",
            "风吹过山，水里有月亮。",
            "我们抬头看天。",
        ],
        "cards": [
            ("花", "花朵", "自然"),
            ("草", "青草", "自然"),
            ("树", "大树", "自然"),
            ("山", "高山", "自然"),
            ("水", "河水", "自然"),
            ("云", "白云", "自然"),
            ("雨", "下雨", "自然"),
            ("风", "大风", "自然"),
            ("天", "蓝天", "自然"),
            ("月", "月亮", "自然"),
        ],
    },
    {
        "title": "第四关 · 香香的饭",
        "subtitle": "食物与味道 · 前鼻韵母 an en in ün",
        "sentences": [
            "妈妈煮了米饭，桌上还有青菜和肉。",
            "我吃了鸡蛋，又吃了香甜的瓜。",
            "桌上的水果真好吃。",
            "我们吃得真开心。",
        ],
        "cards": [
            ("米", "大米", "食物"),
            ("饭", "米饭", "食物"),
            ("菜", "青菜", "食物"),
            ("肉", "牛肉", "食物"),
            ("蛋", "鸡蛋", "食物"),
            ("果", "水果", "食物"),
            ("瓜", "西瓜", "食物"),
            ("甜", "甜瓜", "味道"),
            ("香", "花香", "味道"),
            ("吃", "吃饭", "动作"),
        ],
    },
    {
        "title": "第五关 · 彩色的画",
        "subtitle": "颜色与形状 · 后鼻韵母 ang eng ing ong",
        "sentences": [
            "我画了大大圆圆的太阳，又画了方方的小窗。",
            "我把太阳涂成红色和黄色。",
            "天是蓝蓝的，草是绿绿的。",
            "白白的小羊和黑黑的小狗在画里跑。",
        ],
        "cards": [
            ("红", "红花", "颜色"),
            ("黄", "黄牛", "颜色"),
            ("蓝", "蓝天", "颜色"),
            ("绿", "绿草", "颜色"),
            ("白", "白云", "颜色"),
            ("黑", "黑狗", "颜色"),
            ("大", "大树", "大小"),
            ("小", "小鸟", "大小"),
            ("圆", "圆圆", "形状"),
            ("方", "方方", "形状"),
        ],
    },
    {
        "title": "第六关 · 动一动",
        "subtitle": "动作与感受 · 三拼音节和轻声",
        "sentences": [
            "早上，我跑一跑，跳一跳。",
            "我走一走，看见小鸟在唱歌。",
            "我听见小狗在叫，我说早上好。",
            "我笑一笑，不哭了。晚上，我玩了玩具就睡了。",
        ],
        "cards": [
            ("跑", "跑步", "动作"),
            ("跳", "跳绳", "动作"),
            ("走", "走路", "动作"),
            ("看", "看书", "动作"),
            ("听", "听话", "动作"),
            ("说", "说话", "动作"),
            ("笑", "笑脸", "感受"),
            ("哭", "哭声", "感受"),
            ("玩", "玩具", "动作"),
            ("睡", "睡觉", "动作"),
        ],
    },
    {
        "title": "第七关 · 上学啦",
        "subtitle": "学习与表达 · 翘舌音 zh ch sh r",
        "sentences": [
            "我有一本新书和一张白纸。",
            "我用铅笔在纸上写字，也画画。",
            "老师教我唱歌、读书，还教我数学。",
            "我有问题就问，老师笑着回答。",
        ],
        "cards": [
            ("书", "书本", "学习"),
            ("纸", "白纸", "学习"),
            ("字", "汉字", "学习"),
            ("画", "画画", "学习"),
            ("唱", "唱歌", "学习"),
            ("读", "读书", "学习"),
            ("写", "写字", "学习"),
            ("数", "数学", "学习"),
            ("问", "问好", "表达"),
            ("答", "回答", "表达"),
        ],
    },
    {
        "title": "第八关 · 四季天气",
        "subtitle": "时间与天气 · 平舌音 z c s 和整体认读",
        "sentences": [
            "早上，天晴了。",
            "春天来了，夏天热，秋天凉，冬天冷。",
            "冬天会下雪。",
            "晚上，我看星星和月亮。",
        ],
        "cards": [
            ("早", "早上", "时间"),
            ("晚", "晚上", "时间"),
            ("春", "春天", "季节"),
            ("夏", "夏天", "季节"),
            ("秋", "秋天", "季节"),
            ("冬", "冬天", "季节"),
            ("冷", "冷风", "天气"),
            ("热", "热水", "天气"),
            ("晴", "晴天", "天气"),
            ("雪", "雪花", "天气"),
        ],
    },
    {
        "title": "第九关 · 出门去",
        "subtitle": "交通与方向 · 复韵母与鼻韵母综合",
        "sentences": [
            "爸爸开车，带我上街。",
            "我们经过一座桥，桥下有一条船。",
            "路上的灯亮了，前面就是车站。",
            "我们开得慢慢的，后面的车开得快。",
        ],
        "cards": [
            ("车", "汽车", "交通"),
            ("船", "小船", "交通"),
            ("路", "马路", "交通"),
            ("桥", "石桥", "交通"),
            ("街", "大街", "地点"),
            ("灯", "路灯", "交通"),
            ("快", "快车", "速度"),
            ("慢", "慢慢", "速度"),
            ("前", "前面", "方向"),
            ("后", "后面", "方向"),
        ],
    },
    {
        "title": "第十关 · 星星心愿",
        "subtitle": "愿望与感谢 · 综合复习",
        "sentences": [
            "今夜星光闪闪，我梦见自己许愿。",
            "我有一个小小的心愿，想送给朋友一份礼物。",
            "我们一起唱歌，一起说谢谢。",
            "大家都很快乐。",
        ],
        "cards": [
            ("星", "星星", "愿望"),
            ("光", "月光", "自然"),
            ("梦", "做梦", "愿望"),
            ("乐", "快乐", "感受"),
            ("送", "送花", "动作"),
            ("物", "礼物", "愿望"),
            ("心", "开心", "感受"),
            ("愿", "心愿", "愿望"),
            ("谢", "谢谢", "表达"),
            ("友", "友好", "表达"),
        ],
    },
]

WORD_PINYIN_OVERRIDES = {
    "爸爸": ["bà", "ba"],
    "妈妈": ["mā", "ma"],
    "我们": ["wǒ", "men"],
    "抱抱": ["bào", "bao"],
    "星星": ["xīng", "xing"],
    "朋友": ["péng", "you"],
    "月亮": ["yuè", "liang"],
    "早上": ["zǎo", "shang"],
    "晚上": ["wǎn", "shang"],
    "谢谢": ["xiè", "xie"],
    "鸭子": ["yā", "zi"],
    "蘑菇": ["mó", "gu"],
    "石头": ["shí", "tou"],
    "灯笼": ["dēng", "long"],
}

SENTENCE_PINYIN_OVERRIDES = [
    ("爸爸", ["bà", "ba"]),
    ("妈妈", ["mā", "ma"]),
    ("抱抱", ["bào", "bao"]),
    ("亲亲", ["qīn", "qin"]),
    ("谢谢", ["xiè", "xie"]),
    ("星星", ["xīng", "xing"]),
    ("朋友", ["péng", "you"]),
    ("早上", ["zǎo", "shang"]),
    ("晚上", ["wǎn", "shang"]),
    ("月亮", ["yuè", "liang"]),
    ("我们", ["wǒ", "men"]),
    ("一起", ["yì", "qǐ"]),
    ("一个", ["yí", "gè"]),
    ("一家人", ["yì", "jiā", "rén"]),
    ("一本", ["yì", "běn"]),
    ("一张", ["yì", "zhāng"]),
    ("一条", ["yì", "tiáo"]),
    ("一座", ["yí", "zuò"]),
    ("一份", ["yí", "fèn"]),
    ("一朵", ["yì", "duǒ"]),
    ("一棵", ["yì", "kē"]),
    ("跑一跑", ["pǎo", "yi", "pǎo"]),
    ("跳一跳", ["tiào", "yi", "tiào"]),
    ("走一走", ["zǒu", "yi", "zǒu"]),
    ("笑一笑", ["xiào", "yi", "xiào"]),
    ("吃得", ["chī", "de"]),
    ("开得", ["kāi", "de"]),
    ("路上", ["lù", "shang"]),
    ("蘑菇", ["mó", "gu"]),
    ("石头", ["shí", "tou"]),
    ("灯笼", ["dēng", "long"]),
    ("休息", ["xiū", "xi"]),
]

TONE_BASES = {
    "a": "aāáǎà",
    "o": "oōóǒò",
    "e": "eēéěè",
    "i": "iīíǐì",
    "u": "uūúǔù",
    "ü": "üǖǘǚǜ",
}
TONE_LOOKUP = {}
for base, forms in TONE_BASES.items():
    for tone, char in enumerate(forms):
        if tone == 0:
            continue
        TONE_LOOKUP[char] = (base, tone)


def asset_id(text: str) -> str:
    key = f"audio|{text}|{VOICE}|{RATE}".encode("utf-8")
    return "aud_" + hashlib.sha256(key).hexdigest()[:16]


def word_pinyin(word: str) -> list[str]:
    if word in WORD_PINYIN_OVERRIDES:
        return list(WORD_PINYIN_OVERRIDES[word])
    result = lazy_pinyin(word, style=Style.TONE)
    if len(result) != len(word):
        raise ValueError(f"拼音字数不匹配：{word} -> {result}")
    return result


def sentence_tokens(text: str) -> list[dict]:
    chars = list(text)
    raw = pinyin(text, style=Style.TONE)
    if len(raw) != len(chars):
        raise ValueError(f"句子拼音对齐失败：{text} -> {raw}")

    result = []
    for char, item in zip(chars, raw):
        if re.match(r"[\u4e00-\u9fff]", char):
            result.append({"char": char, "pinyin": item[0] if item else ""})
        else:
            result.append({"char": char, "pinyin": ""})

    for term, term_pinyin in SENTENCE_PINYIN_OVERRIDES:
        start = 0
        while True:
            index = text.find(term, start)
            if index < 0:
                break
            if len(term_pinyin) != len(term):
                raise ValueError(f"轻声覆盖长度不匹配：{term}")
            for offset, value in enumerate(term_pinyin):
                result[index + offset]["pinyin"] = value
            start = index + 1

    return result


def target_pinyin(char: str) -> str:
    return lazy_pinyin(char, style=Style.TONE)[0]


def pinyin_options(py: str) -> list[str]:
    for index, char in enumerate(py):
        if char in TONE_LOOKUP:
            base, tone = TONE_LOOKUP[char]
            alternatives = {
                1: [2, 4],
                2: [1, 3],
                3: [1, 4],
                4: [1, 2],
            }[tone]
            result = [py]
            for other in alternatives:
                replaced = py[:index] + TONE_BASES[base][other] + py[index + 1 :]
                result.append(replaced)
            return result
    raise ValueError(f"无法生成声调选项：{py}")


def char_options(target: str, level_cards: list[tuple[str, str, str]]) -> list[str]:
    chars = [item[0] for item in level_cards if item[0] != target]
    if len(chars) < 2:
        raise ValueError(f"同关干扰字不足：{target}")
    return [target, chars[0], chars[1]]


def full_text(level: dict) -> str:
    return "".join(level["sentences"])


def card_id(char: str) -> str:
    tone3 = lazy_pinyin(char, style=Style.TONE3)[0]
    return tone3.lower()


def build_assets_texts() -> dict[str, str]:
    texts: dict[str, str] = {}
    for level in LEVELS:
        for _, word, _ in level["cards"]:
            texts[asset_id(word)] = word
        for sentence in level["sentences"]:
            texts[asset_id(sentence)] = sentence
        texts[asset_id(full_text(level))] = full_text(level)
    return texts


async def synthesize(text: str, target: Path, semaphore: asyncio.Semaphore, label: str) -> None:
    async with semaphore:
        mp3 = TMP / f"{target.stem}.mp3"
        temp_wav = TMP / f"{target.stem}.wav"
        for attempt in range(4):
            try:
                communicate = edge_tts.Communicate(text, VOICE, rate=RATE)
                await communicate.save(str(mp3))
                await asyncio.to_thread(
                    subprocess.run,
                    [
                        "ffmpeg",
                        "-y",
                        "-loglevel",
                        "error",
                        "-i",
                        str(mp3),
                        "-ar",
                        "44100",
                        "-ac",
                        "1",
                        "-c:a",
                        "pcm_s16le",
                        str(temp_wav),
                    ],
                    check=True,
                )
                if temp_wav.stat().st_size < 1000:
                    raise RuntimeError("生成的音频为空")
                shutil.move(str(temp_wav), str(target))
                mp3.unlink(missing_ok=True)
                print(f"[tts] {label} -> {target.name}")
                return
            except Exception as error:
                mp3.unlink(missing_ok=True)
                temp_wav.unlink(missing_ok=True)
                if attempt == 3:
                    raise RuntimeError(f"合成失败：{text}") from error
                await asyncio.sleep(1.5 * (attempt + 1))


async def ensure_all_audio(asset_texts: dict[str, str]) -> None:
    TMP.mkdir(parents=True, exist_ok=True)
    SERVER_ASSETS.mkdir(parents=True, exist_ok=True)
    CLIENT_ASSETS = APP_PACKS / PACK_ID / "assets" / "audio"
    CLIENT_ASSETS.mkdir(parents=True, exist_ok=True)

    tasks = []
    semaphore = asyncio.Semaphore(CONCURRENCY)
    reused = 0
    pending: list[tuple[str, str, Path]] = []

    for aid, text in sorted(asset_texts.items(), key=lambda item: item[1]):
        target = SERVER_ASSETS / f"{aid}.wav"
        client_target = CLIENT_ASSETS / f"{aid}.wav"
        if target.exists() and target.stat().st_size > 1000:
            if not client_target.exists():
                shutil.copyfile(target, client_target)
            reused += 1
            continue
        if client_target.exists() and client_target.stat().st_size > 1000:
            shutil.copyfile(client_target, target)
            reused += 1
            continue
        pending.append((aid, text, target))

    print(f"[tts] 复用 {reused} 个音频，需要生成 {len(pending)} 个")
    for index, (aid, text, target) in enumerate(pending, start=1):
        tasks.append(synthesize(text, target, semaphore, f"{index}/{len(pending)} {text}"))

    await asyncio.gather(*tasks)

    for aid in asset_texts:
        target = SERVER_ASSETS / f"{aid}.wav"
        client_target = CLIENT_ASSETS / f"{aid}.wav"
        if not client_target.exists() or client_target.stat().st_size != target.stat().st_size:
            shutil.copyfile(target, client_target)

    shutil.rmtree(TMP, ignore_errors=True)


def build_manifest() -> dict:
    catalog = {}
    for aid, text in sorted(build_assets_texts().items()):
        path = SERVER_ASSETS / f"{aid}.wav"
        if not path.exists():
            raise FileNotFoundError(path)
        payload = path.read_bytes()
        catalog[aid] = {
            "kind": "audio",
            "text": text,
            "voice": VOICE,
            "rate": RATE,
            "file": f"audio/{aid}.wav",
            "sha256": hashlib.sha256(payload).hexdigest(),
            "bytes": len(payload),
        }

    return {
        "schemaVersion": 1,
        "packId": PACK_ID,
        "name": PACK_NAME,
        "description": PACK_DESCRIPTION,
        "version": PACK_VERSION,
        "createdAt": datetime.now().astimezone().isoformat(timespec="seconds"),
        "voice": VOICE,
        "rate": RATE,
        "levels": [
            {
                "levelId": level_id,
                "title": level["title"],
                "subtitle": level["subtitle"],
                "order": index,
                "cardCount": len(level["cards"]),
            }
            for index, (level_id, level) in enumerate(zip(LEVEL_IDS, LEVELS), start=1)
        ],
        "assets": catalog,
    }


def build_level(level_id: str, level: dict) -> dict:
    cards = []
    used_ids = set()
    for char, word, category in level["cards"]:
        pys = word_pinyin(word)
        target_index = word.index(char)
        target_py = target_pinyin(char)
        cid = card_id(char)
        if cid in used_ids:
            cid = f"{cid}-{char}"
        used_ids.add(cid)

        cards.append(
            {
                "id": cid,
                "character": char,
                "pinyin": target_py,
                "word": word,
                "wordTokens": [
                    {"char": ch, "pinyin": py} for ch, py in zip(word, pys)
                ],
                "targetIndex": target_index,
                "category": category,
                "charToPinyinOptions": pinyin_options(target_py),
                "pinyinToCharOptions": char_options(char, level["cards"]),
                "audioAssetId": asset_id(word),
            }
        )

    sentences = []
    for index, sentence in enumerate(level["sentences"], start=1):
        sentences.append(
            {
                "id": f"intro{index}",
                "text": sentence,
                "tokens": sentence_tokens(sentence),
                "audioAssetId": asset_id(sentence),
            }
        )

    return {
        "levelId": level_id,
        "title": level["title"],
        "subtitle": level["subtitle"],
        "intro": {
            "title": "故事导入",
            "fullText": full_text(level),
            "fullAudioAssetId": asset_id(full_text(level)),
            "sentences": sentences,
        },
        "cards": cards,
    }


def validate() -> None:
    targets = []
    for level in LEVELS:
        if len(level["cards"]) != 10:
            raise ValueError(f"{level['title']} 不是 10 个词")
        if len(level["sentences"]) != 4:
            raise ValueError(f"{level['title']} 不是 4 句故事")
        story = full_text(level)
        for char, word, _ in level["cards"]:
            if char not in word:
                raise ValueError(f"{char} 不在词语 {word} 中")
            if char not in story:
                raise ValueError(f"{char} 没有出现在 {level['title']} 的故事里")
            if not target_pinyin(char):
                raise ValueError(f"缺少拼音：{char}")
            targets.append(char)
        print(f"[story] {level['title']}：{story}")

    duplicates = sorted({char for char in targets if targets.count(char) > 1})
    if duplicates:
        raise ValueError(f"跨关卡目标字重复：{duplicates}")

    print(f"[stats] 关卡 {len(LEVELS)}，目标字 {len(targets)}，跨关重复 0")

    initials = set()
    finals = set()
    for char in targets:
        initials.add(lazy_pinyin(char, style=Style.INITIALS, strict=False)[0])
        finals.add(lazy_pinyin(char, style=Style.FINALS, strict=False)[0])
    print(f"[pinyin] 声母覆盖：{' '.join(sorted(initials))}")
    print(f"[pinyin] 韵母覆盖：{' '.join(sorted(finals))}")


def write_files(manifest: dict) -> None:
    server_pack = SERVER_PACKS / PACK_ID
    client_pack = APP_PACKS / PACK_ID
    server_levels = server_pack / "levels"
    client_levels = client_pack / "levels"
    server_levels.mkdir(parents=True, exist_ok=True)
    client_levels.mkdir(parents=True, exist_ok=True)

    manifest_text = json.dumps(manifest, ensure_ascii=False, indent=2)
    for directory in (server_pack, client_pack):
        (directory / "pack.json").write_text(manifest_text, encoding="utf-8")

    for level_id, level in zip(LEVEL_IDS, LEVELS):
        text = json.dumps(build_level(level_id, level), ensure_ascii=False, indent=2)
        (server_levels / f"{level_id}.json").write_text(text, encoding="utf-8")
        (client_levels / f"{level_id}.json").write_text(text, encoding="utf-8")

    keep_ids = set(manifest["assets"].keys())
    for directory in (SERVER_ASSETS, client_pack / "assets" / "audio"):
        for path in directory.glob("*.wav"):
            if path.stem not in keep_ids:
                path.unlink()

    for levels_dir, valid_ids in (
        (server_levels, set(LEVEL_IDS)),
        (client_levels, set(LEVEL_IDS)),
    ):
        for path in levels_dir.glob("*.json"):
            if path.stem not in valid_ids:
                path.unlink()

    default_config = {
        "serverUrl": "http://127.0.0.1:5088",
        "packId": PACK_ID,
        "levelId": LEVEL_IDS[0],
    }
    (APP_PACKS / "default-pack.json").write_text(
        json.dumps(default_config, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def verify(manifest: dict) -> None:
    for level_id in LEVEL_IDS:
        for root in (
            SERVER_PACKS / PACK_ID / "levels",
            APP_PACKS / PACK_ID / "levels",
        ):
            path = root / f"{level_id}.json"
            if not path.exists():
                raise FileNotFoundError(path)
        for root in (
            SERVER_ASSETS,
            APP_PACKS / PACK_ID / "assets" / "audio",
        ):
            for asset in manifest["assets"].values():
                path = root / asset["file"].split("/", 1)[1]
                if not path.exists() or path.stat().st_size != asset["bytes"]:
                    raise ValueError(f"素材校验失败：{path}")

    total_refs = sum(len(level["cards"]) + len(level["sentences"]) + 1 for level in LEVELS)
    print(f"[verify] 音频引用 {total_refs} 处，实际文件 {len(manifest['assets'])} 个")
    print(f"[verify] 包 {PACK_NAME} v{PACK_VERSION}，{len(LEVELS)} 关，每关 10 词")


def export_child_assets() -> None:
    """把默认素材包复制成安卓端可解压的 MauiAsset，并生成文件清单。"""
    target_root = CHILD_RAW
    if target_root.exists():
        shutil.rmtree(target_root)
    target_root.mkdir(parents=True, exist_ok=True)

    shutil.copyfile(APP_PACKS / "default-pack.json", target_root / "default-pack.json")
    shutil.copytree(APP_PACKS / PACK_ID, target_root / PACK_ID)

    files = ["default-pack.json"]
    for path in sorted((target_root / PACK_ID).rglob("*")):
        if path.is_file():
            files.append(path.relative_to(target_root).as_posix())

    (target_root / "filelist.txt").write_text("\n".join(files), encoding="utf-8")
    print(f"[child] 导出 {len(files)} 个文件到 {target_root}")


async def main(skip_audio: bool, with_child: bool) -> None:
    validate()
    if not skip_audio:
        await ensure_all_audio(build_assets_texts())
    manifest = build_manifest()
    write_files(manifest)
    verify(manifest)
    if with_child:
        export_child_assets()
    print(f"[done] packId={PACK_ID}")


if __name__ == "__main__":
    asyncio.run(
        main("--skip-audio" in sys.argv, "--with-child" in sys.argv)
    )
