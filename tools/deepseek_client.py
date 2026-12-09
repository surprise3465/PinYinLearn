from __future__ import annotations

import json
import os
import re
from pathlib import Path

import requests

PROMPT_DIR = Path(__file__).resolve().parent / "prompts"
KEY_FILE = Path(
    os.environ.get(
        "PINYIN_DEEPSEEK_KEY_FILE",
        str(Path.home() / ".pinyinlearn" / "deepseek_api_key.txt"),
    )
)

MOCK_STORY = [
    "小鹿和小熊在森林里采蘑菇。",
    "小鹿看见红花，小熊看见大树。",
    "他们坐在石头上休息，石头旁边有一条小河。",
    "天黑了，他们提着灯笼回家。",
]

MOCK_DRAFT = {
    "titleText": "森林里的朋友",
    "subtitle": "家长创作 · 自然与动物",
    "cards": [
        {"character": "鹿", "word": "小鹿", "category": "动物"},
        {"character": "熊", "word": "小熊", "category": "动物"},
        {"character": "森", "word": "森林", "category": "自然"},
        {"character": "蘑", "word": "蘑菇", "category": "自然"},
        {"character": "红", "word": "红花", "category": "颜色"},
        {"character": "树", "word": "大树", "category": "自然"},
        {"character": "石", "word": "石头", "category": "自然"},
        {"character": "河", "word": "小河", "category": "自然"},
        {"character": "灯", "word": "灯笼", "category": "物品"},
        {"character": "回", "word": "回家", "category": "动作"},
    ],
}

SAMPLE_SOURCE = (
    "小鹿和小熊在森林里采蘑菇。"
    "小鹿看见红花，小熊看见大树。"
    "他们坐在石头上休息，石头旁边有一条小河。"
    "天黑了，他们提着灯笼回家。"
)


class DeepSeekError(RuntimeError):
    pass


def is_mock() -> bool:
    return os.environ.get("PINYIN_AI_MOCK", "").lower() in {"1", "true", "yes", "on"}


def api_key() -> str:
    env_key = os.environ.get("DEEPSEEK_API_KEY", "").strip()
    if env_key:
        return env_key
    if KEY_FILE.exists():
        return KEY_FILE.read_text(encoding="utf-8").strip()
    return ""


def is_configured() -> bool:
    return bool(api_key())


def _render(name: str, **values: str) -> str:
    text = (PROMPT_DIR / name).read_text(encoding="utf-8")
    for key, value in values.items():
        text = text.replace("{{" + key + "}}", value)
    return text


def _extract_json(content: str) -> dict:
    content = content.strip()
    if content.startswith("```"):
        content = re.sub(r"^```(?:json)?\s*", "", content, flags=re.IGNORECASE)
        content = re.sub(r"\s*```$", "", content)
    try:
        return json.loads(content)
    except json.JSONDecodeError:
        start = content.find("{")
        end = content.rfind("}")
        if start >= 0 and end > start:
            return json.loads(content[start : end + 1])
        raise


def _chat_json(system: str, user: str, temperature: float = 0.4) -> dict:
    key = api_key()
    if not key:
        raise DeepSeekError("未配置 DeepSeek API Key，无法调用 DeepSeek。")

    base = os.environ.get("DEEPSEEK_BASE_URL", "https://api.deepseek.com").rstrip("/")
    model = os.environ.get("DEEPSEEK_MODEL", "deepseek-chat")
    url = f"{base}/chat/completions"
    payload = {
        "model": model,
        "messages": [
            {"role": "system", "content": system},
            {"role": "user", "content": user},
        ],
        "temperature": temperature,
        "max_tokens": 2000,
        "response_format": {"type": "json_object"},
        "stream": False,
    }
    headers = {
        "Authorization": f"Bearer {key}",
        "Content-Type": "application/json",
    }

    response = requests.post(url, headers=headers, json=payload, timeout=120)
    if response.status_code == 400 and "response_format" in response.text:
        payload.pop("response_format", None)
        response = requests.post(url, headers=headers, json=payload, timeout=120)

    if response.status_code >= 400:
        raise DeepSeekError(f"DeepSeek 请求失败（{response.status_code}）：{response.text[:300]}")

    try:
        body = response.json()
        content = body["choices"][0]["message"]["content"]
    except (ValueError, KeyError, IndexError) as error:
        raise DeepSeekError("DeepSeek 返回格式不正确。") from error

    try:
        return _extract_json(content)
    except json.JSONDecodeError as error:
        raise DeepSeekError("DeepSeek 返回的内容不是合法 JSON。") from error


def generate_story(source_text: str, theme: str) -> list[str]:
    if is_mock():
        return list(MOCK_STORY)

    system = _render("story_system.txt")
    user = _render(
        "story_user.txt",
        SOURCE_TEXT=source_text,
        THEME=theme or "由素材自然延展",
    )
    data = _chat_json(system, user, temperature=0.5)
    sentences = data.get("sentences")
    if not isinstance(sentences, list) or len(sentences) != 4:
        raise DeepSeekError("AI 没有返回 4 句故事，请重试。")
    if not all(isinstance(sentence, str) and sentence.strip() for sentence in sentences):
        raise DeepSeekError("AI 返回的故事句为空，请重试。")
    return [sentence.strip() for sentence in sentences]


def generate_cards(
    source_text: str,
    sentences: list[str],
    existing_chars: list[str],
    existing_words: list[str],
    level_number: int,
    errors: list[dict] | None = None,
) -> dict:
    if is_mock():
        return json.loads(json.dumps(MOCK_DRAFT, ensure_ascii=False))

    system = _render(
        "cards_system.txt",
        CATEGORY_LIST="、".join(
            [
                "家人", "问候", "感情", "身体", "动作", "动物", "自然",
                "食物", "味道", "颜色", "大小", "形状", "学习", "表达",
                "时间", "季节", "天气", "交通", "地点", "速度", "方向",
                "愿望", "物品", "植物", "其他",
            ]
        ),
        EXISTING_CHARS="、".join(existing_chars) if existing_chars else "无",
        EXISTING_WORDS="、".join(existing_words) if existing_words else "无",
        LEVEL_NUMBER=str(level_number),
    )
    error_text = "\n".join(
        f"- [{item.get('code', 'ERROR')}] {item.get('message', '')}" for item in errors or []
    ) or "无"
    user = _render(
        "cards_user.txt",
        SOURCE_TEXT=source_text,
        SENTENCES="\n".join(sentences),
        ERRORS=error_text,
    )
    return _chat_json(system, user, temperature=0.35)
