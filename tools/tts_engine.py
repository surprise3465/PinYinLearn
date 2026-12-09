from __future__ import annotations

import asyncio
import hashlib
import shutil
import subprocess
import sys
from pathlib import Path

import edge_tts


def _metadata(asset_id: str, target: Path) -> dict:
    payload = target.read_bytes()
    return {
        "kind": "audio",
        "text": "",
        "voice": "",
        "rate": "",
        "file": f"audio/{asset_id}.wav",
        "sha256": hashlib.sha256(payload).hexdigest(),
        "bytes": len(payload),
    }


async def _synthesize(
    text: str,
    asset_id: str,
    target: Path,
    temp_dir: Path,
    voice: str,
    rate: str,
    semaphore: asyncio.Semaphore,
) -> None:
    async with semaphore:
        mp3 = temp_dir / f"{asset_id}.mp3"
        temp_wav = temp_dir / f"{asset_id}.wav"
        for attempt in range(4):
            try:
                communicate = edge_tts.Communicate(text, voice, rate=rate)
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
                print(f"[tts] {text} -> {asset_id}.wav", file=sys.stderr)
                return
            except Exception as error:
                mp3.unlink(missing_ok=True)
                temp_wav.unlink(missing_ok=True)
                if attempt == 3:
                    raise RuntimeError(f"TTS 合成失败：{text}") from error
                await asyncio.sleep(1.5 * (attempt + 1))


async def ensure_assets(
    asset_texts: dict[str, str],
    staging_dir: Path,
    server_assets: Path,
    existing_assets: dict[str, dict],
    voice: str,
    rate: str,
    concurrency: int = 3,
) -> dict[str, dict]:
    staging_audio = staging_dir / "audio"
    staging_audio.mkdir(parents=True, exist_ok=True)
    server_assets.mkdir(parents=True, exist_ok=True)
    temp_dir = staging_dir / ".tts_tmp"
    temp_dir.mkdir(parents=True, exist_ok=True)

    catalog: dict[str, dict] = {}
    pending: list[tuple[str, str, Path]] = []
    semaphore = asyncio.Semaphore(concurrency)

    for asset_id, text in sorted(asset_texts.items(), key=lambda item: item[1]):
        existing = existing_assets.get(asset_id)
        server_file = server_assets / f"{asset_id}.wav"
        if existing and server_file.exists() and server_file.stat().st_size == existing.get("bytes", server_file.stat().st_size):
            catalog[asset_id] = dict(existing)
            continue

        target = staging_audio / f"{asset_id}.wav"
        if target.exists() and target.stat().st_size > 1000:
            entry = _metadata(asset_id, target)
            entry["text"] = text
            entry["voice"] = voice
            entry["rate"] = rate
            catalog[asset_id] = entry
            continue

        pending.append((asset_id, text, target))

    print(f"[tts] reuse={len(catalog)} generate={len(pending)}", file=sys.stderr)
    await asyncio.gather(
        *[
            _synthesize(text, asset_id, target, temp_dir, voice, rate, semaphore)
            for asset_id, text, target in pending
        ]
    )

    for asset_id, text, target in pending:
        entry = _metadata(asset_id, target)
        entry["text"] = text
        entry["voice"] = voice
        entry["rate"] = rate
        catalog[asset_id] = entry

    shutil.rmtree(temp_dir, ignore_errors=True)
    return catalog
