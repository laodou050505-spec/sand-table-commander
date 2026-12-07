"""
10 大开局首发主力角色（蓝 5 + 红 5）Tripo P2 四边面建模 + Smart UV + Mixamo Biped 绑骨批处理脚本。
单进程智能并发调度：最多保持有限活跃云端任务，遇 429 自动退避并优先推进已在途任务，支持断点续传。
"""
import argparse
import json
import pathlib
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api

PROJ = pathlib.Path(__file__).resolve().parents[2]
REFS_DIR = PROJ / "ArtSource" / "StylizedCartoon" / "refs"
MODELS_DIR = PROJ / "ArtSource" / "StylizedCartoon" / "models"

STARTER_ROSTER = [
    "kd_knight",
    "kd_archer",
    "kd_swordsman",
    "kd_footman",
    "kd_spearman",
    "cl_warrior",
    "cl_hunter",
    "cl_berserker",
    "cl_wolfrider",
    "cl_pikeman",
]

DONE_STATES = {"success", "completed"}
BAD_STATES = {"failed", "cancelled", "canceled", "banned", "expired"}


def _load(sf: pathlib.Path) -> dict:
    return json.loads(sf.read_text(encoding="utf-8")) if sf.exists() else {}


def _save(sf: pathlib.Path, st: dict):
    sf.parent.mkdir(parents=True, exist_ok=True)
    sf.write_text(json.dumps(st, indent=2, ensure_ascii=False), encoding="utf-8")


def _advance(cfg: api.EnvConfig, name: str, allow_new_submit: bool, faces: int = 8000):
    """推进单个角色状态；返回 (状态文本, 本步是否发起过新云端提交, 是否遭遇限流)。"""
    ref_path = REFS_DIR / f"{name}.png"
    if not ref_path.exists():
        return ("missing-ref", False, False)

    folder = MODELS_DIR / name
    folder.mkdir(parents=True, exist_ok=True)
    sf = folder / "state.json"
    st = _load(sf)

    if st.get("done") and (folder / "rig.glb").exists():
        return ("done", False, False)

    if "ref_token" not in st:
        if not allow_new_submit:
            return ("queued-upload", False, False)
        st["ref_token"] = api.tripo_upload(cfg, ref_path)
        _save(sf, st)
        return ("uploaded", True, False)

    if "mv" not in st:
        if not allow_new_submit:
            return ("queued-mv", False, False)
        try:
            st["mv"] = api.tripo_v3_post(cfg, "/generation/image-to-multiview", {"input": st["ref_token"]})
            _save(sf, st)
            return ("mv-submitted", True, False)
        except api.BusyError:
            return ("queued-mv(429)", False, True)
    if "mv_result" not in st:
        d = api.tripo_poll(cfg, st["mv"])
        s = d.get("status")
        if s in BAD_STATES:
            st.pop("mv", None)
            _save(sf, st)
            return (f"mv-{s}(retry)", False, False)
        if s not in DONE_STATES:
            return (f"mv-{s}", False, False)
        st["mv_result"] = d
        _save(sf, st)
        out = api.extract_nested_dict(
            d.get("output") or {},
            ("front_view_url", "left_view_url", "back_view_url", "right_view_url"),
        )
        for k in ("front", "left", "back", "right"):
            u = out.get(f"{k}_view_url")
            if isinstance(u, str) and u.startswith("http"):
                api.download_file(u, folder / f"view_{k}.png")
        return ("mv-done", False, False)

    if "model" not in st:
        if not allow_new_submit:
            return ("queued-p2", False, False)
        seed = 20261204 + sum(ord(c) for c in name) + 97 * st.get("retries", 0)
        body = {
            "inputs": [{"task_id": st["mv"]}],
            "model": "P2-20260801",
            "face_limit": faces,
            "quad": True,
            "texture": True,
            "pbr": False,
            "model_seed": seed,
        }
        try:
            st["model"] = api.tripo_v3_post(cfg, "/generation/multiview-to-model", body)
            _save(sf, st)
            return ("p2-submitted", True, False)
        except api.BusyError:
            return ("queued-p2(429)", False, True)
    if "model_result" not in st:
        d = api.tripo_poll(cfg, st["model"])
        s = d.get("status")
        if s in BAD_STATES:
            st["retries"] = st.get("retries", 0) + 1
            st.pop("model", None)
            _save(sf, st)
            return (f"p2-{s}(retry)", False, False)
        if s not in DONE_STATES:
            return (f"p2-{s}", False, False)
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "model.glb")):
            return ("p2-download-retry", False, False)
        st["model_result"] = d
        _save(sf, st)
        return ("p2-done", False, False)

    if "uv" not in st and not st.get("uv_skipped"):
        if not allow_new_submit:
            return ("queued-uv", False, False)
        try:
            st["uv"] = api.tripo_v3_post(cfg, "/mesh/uv", {"input": st["model"], "bake": True})
            _save(sf, st)
            return ("uv-submitted", True, False)
        except api.BusyError:
            return ("queued-uv(429)", False, True)
        except Exception as e:
            if "429" in str(e) or "too many" in str(e).lower():
                return ("queued-uv(429)", False, True)
            st["uv_skipped"] = str(e)[:240]
            _save(sf, st)
    if "uv" in st and "uv_result" not in st and not st.get("uv_skipped"):
        d = api.tripo_poll(cfg, st["uv"])
        s = d.get("status")
        if s in BAD_STATES:
            st["uv_skipped"] = f"status:{s}"
            _save(sf, st)
        elif s not in DONE_STATES:
            return (f"uv-{s}", False, False)
        else:
            out = d.get("output") or {}
            u = api.extract_model_url(out)
            if u and api.download_file(u, folder / "smart_uv.glb"):
                uv_meta = api.extract_nested_dict(out, ("uv_render_url",))
                uv_img = uv_meta.get("uv_render_url")
                if isinstance(uv_img, str) and uv_img.startswith("http"):
                    api.download_file(uv_img, folder / "uv_layout.png")
                st["uv_result"] = d
                _save(sf, st)
                return ("uv-done", False, False)
            return ("uv-download-retry", False, False)

    if "rig" not in st:
        if not allow_new_submit:
            return ("queued-rig", False, False)
        rig_source = st["uv"] if (st.get("uv_result") and not st.get("rig_fallback_model")) else st["model"]
        try:
            st["rig"] = api.tripo_v2_post(
                cfg,
                {
                    "type": "animate_rig",
                    "original_model_task_id": rig_source,
                    "out_format": "glb",
                    "rig_type": "biped",
                    "spec": "mixamo",
                    "model_version": "v1.0-20240301",
                },
            )
            st["rig_source_used"] = rig_source
            _save(sf, st)
            return ("rig-submitted", True, False)
        except api.BusyError:
            return ("queued-rig(429)", False, True)
        except Exception as e:
            if "429" in str(e) or "too many" in str(e).lower():
                return ("queued-rig(429)", False, True)
            if not st.get("rig_fallback_model") and rig_source != st["model"]:
                st["rig_fallback_model"] = True
                _save(sf, st)
                return ("rig-retry-on-p2", False, False)
            raise
    if "rig_result" not in st:
        d = api.tripo_poll(cfg, st["rig"])
        s = d.get("status")
        if s in BAD_STATES:
            if not st.get("rig_fallback_model") and st.get("rig_source_used") != st["model"]:
                st["rig_fallback_model"] = True
                st.pop("rig", None)
                _save(sf, st)
                return ("rig-fallback-p2", False, False)
            st["rig_error"] = d
            _save(sf, st)
            return (f"rig-{s}", False, False)
        if s not in DONE_STATES:
            return (f"rig-{s}", False, False)
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "rig.glb")):
            return ("rig-download-retry", False, False)
        st["rig_result"] = d
        st["done"] = True
        _save(sf, st)
        return ("done", False, False)

    st["done"] = True
    _save(sf, st)
    return ("done", False, False)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--names", nargs="*", default=STARTER_ROSTER)
    ap.add_argument("--status", action="store_true")
    args = ap.parse_args()

    targets = [n for n in args.names if n in STARTER_ROSTER] or STARTER_ROSTER
    if args.status:
        for n in targets:
            sf = MODELS_DIR / n / "state.json"
            st = _load(sf)
            has_rig = (MODELS_DIR / n / "rig.glb").exists()
            print(f"{n:14s}: done={st.get('done', False)} has_rig={has_rig} keys={list(st.keys())}")
        return

    cfg = api.EnvConfig()
    for rnd in range(260):
        summary = {}
        all_terminal = True
        rate_limited = False
        new_submits = 0
        for n in targets:
            allow = (not rate_limited) and (new_submits < 3)
            try:
                res, submitted, hit_429 = _advance(cfg, n, allow_new_submit=allow)
                if submitted:
                    new_submits += 1
                    time.sleep(1.0)
                if hit_429:
                    rate_limited = True
            except Exception as e:
                res = f"err({str(e)[:60]})"
            summary[n] = res
            if res not in ("done", "missing-ref", "rig-failed") and not res.startswith("err("):
                all_terminal = False
        print(f"[轮次 {rnd:03d}] " + " | ".join(f"{k}:{v}" for k, v in summary.items()), flush=True)
        if all_terminal:
            break
        time.sleep(8 if not rate_limited else 12)


if __name__ == "__main__":
    main()
