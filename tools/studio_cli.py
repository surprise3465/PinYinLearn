from __future__ import annotations

import argparse
import asyncio
import json
import os
import sys
import uuid
from pathlib import Path

import deepseek_client
import studio_engine
import tts_engine


def emit(payload: dict, exit_code: int = 0) -> None:
    print(json.dumps(payload, ensure_ascii=False))
    raise SystemExit(exit_code)


def fail(error: Exception, code: str = "STUDIO_ERROR") -> None:
    details = getattr(error, "details", [])
    emit(
        {
            "ok": False,
            "code": getattr(error, "code", code),
            "error": str(error),
            "details": details,
        },
        exit_code=1,
    )


def command_analyze(args) -> None:
    text = Path(args.text_file).read_text(encoding="utf-8-sig")
    result = studio_engine.analyze_source(
        text,
        Path(args.pack_dir),
        max_chars=args.max_chars,
        min_new_words=args.min_new_words,
    )
    emit({"ok": True, **result})


def command_story(args) -> None:
    if args.mock:
        os.environ["PINYIN_AI_MOCK"] = "1"
    text = Path(args.text_file).read_text(encoding="utf-8-sig")
    sentences = deepseek_client.generate_story(text, args.theme or "")
    emit({"ok": True, "sentences": sentences, "mock": deepseek_client.is_mock()})


def command_draft(args) -> None:
    job_path = Path(args.job_file)
    job = json.loads(job_path.read_text(encoding="utf-8-sig"))
    if job.get("mock"):
        os.environ["PINYIN_AI_MOCK"] = "1"

    source_text = str(job.get("sourceText", "")).strip()
    raw_sentences = job.get("sentences") or []
    theme = str(job.get("theme", "")).strip()
    pack_dir = Path(job["packDir"])
    staging_dir = Path(job["stagingDir"])
    assets_dir = Path(job["assetsDir"])
    staging_dir.mkdir(parents=True, exist_ok=True)

    analysis = studio_engine.analyze_source(source_text, pack_dir)
    if not analysis["canGenerate"]:
        code = "SOURCE_TOO_LONG" if analysis["charCount"] > analysis["maxChars"] else "NOT_ENOUGH_NEW_WORDS"
        emit(
            {
                "ok": False,
                "code": code,
                "error": analysis["message"],
                "details": analysis,
            },
            exit_code=1,
        )

    sentences, sentence_errors = studio_engine.normalize_sentences(raw_sentences)
    if sentence_errors:
        emit(
            {
                "ok": False,
                "code": "SENTENCE_INVALID",
                "error": sentence_errors[0]["message"],
                "details": sentence_errors,
            },
            exit_code=1,
        )

    vocab = studio_engine.load_pack_vocabulary(pack_dir)
    errors: list[dict] = []
    draft = None
    for attempt in range(1, 4):
        try:
            draft = deepseek_client.generate_cards(
                source_text,
                sentences,
                vocab["chars"],
                vocab["words"],
                vocab["nextOrder"],
                errors,
            )
        except deepseek_client.DeepSeekError as error:
            code = "AI_NOT_CONFIGURED" if not deepseek_client.is_configured() else "AI_FAILED"
            fail(error, code)
            return

        errors, stats = studio_engine.validate_card_draft(draft, source_text, sentences, vocab)
        if not errors:
            break
        print(f"[draft] attempt {attempt} invalid: {errors}", file=sys.stderr)

    if errors:
        emit(
            {
                "ok": False,
                "code": "VALIDATION_FAILED",
                "error": "AI 草稿未通过校验，请调整素材或再试一次。",
                "details": errors,
                "draft": draft,
            },
            exit_code=1,
        )

    level_id = str(uuid.uuid4())
    level_json = studio_engine.build_level_from_draft(draft, sentences, level_id, vocab)
    asset_texts = studio_engine.collect_audio_texts(level_json)
    existing_assets = vocab["manifest"].get("assets", {})
    try:
        asset_catalog = asyncio.run(
            tts_engine.ensure_assets(
                asset_texts,
                staging_dir,
                assets_dir,
                existing_assets,
                studio_engine.bp.VOICE,
                studio_engine.bp.RATE,
            )
        )
    except Exception as error:
        fail(error, "TTS_FAILED")

    cards = studio_engine.collect_card_flags(level_json, source_text, set(vocab["words"]))
    result = {
        "ok": True,
        "jobId": job.get("jobId", ""),
        "levelId": level_id,
        "title": level_json["title"],
        "subtitle": level_json["subtitle"],
        "sentences": sentences,
        "cards": cards,
        "sourceStats": analysis,
        "stats": stats,
        "attempts": attempt,
        "mock": deepseek_client.is_mock(),
        "stagingDir": str(staging_dir),
        "levelFile": str(staging_dir / "level.json"),
    }
    studio_engine.write_staging(staging_dir, level_json, asset_catalog, result)
    print(f"[draft] ready: {level_json['title']}", file=sys.stderr)
    emit(result)


def command_publish(args) -> None:
    job = json.loads(Path(args.job_file).read_text(encoding="utf-8-sig"))
    result = studio_engine.publish_level(
        Path(job["stagingDir"]),
        Path(job["packDir"]),
        Path(job["assetsDir"]),
    )
    emit(result)


def main() -> None:
    parser = argparse.ArgumentParser(description="拼音桥 Studio 生成工具")
    sub = parser.add_subparsers(dest="command", required=True)

    analyze = sub.add_parser("analyze")
    analyze.add_argument("--text-file", required=True)
    analyze.add_argument("--pack-dir", required=True)
    analyze.add_argument("--max-chars", type=int, default=studio_engine.MAX_SOURCE_CHARS)
    analyze.add_argument("--min-new-words", type=int, default=studio_engine.MIN_NEW_WORDS)

    story = sub.add_parser("story")
    story.add_argument("--text-file", required=True)
    story.add_argument("--theme", default="")
    story.add_argument("--mock", action="store_true")

    draft = sub.add_parser("draft")
    draft.add_argument("--job-file", required=True)

    publish = sub.add_parser("publish")
    publish.add_argument("--job-file", required=True)

    args = parser.parse_args()
    try:
        if args.command == "analyze":
            command_analyze(args)
        elif args.command == "story":
            command_story(args)
        elif args.command == "draft":
            command_draft(args)
        elif args.command == "publish":
            command_publish(args)
    except SystemExit:
        raise
    except Exception as error:
        fail(error)


if __name__ == "__main__":
    main()
