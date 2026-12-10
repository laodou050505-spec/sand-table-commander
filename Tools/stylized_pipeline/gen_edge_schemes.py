"""
12-09 布景方案图：领导反馈“沙盘边缘的装饰还是太乱，要用大中小分级 + 引导”。
一次性生成 4 个不同构图思路的参考图（Lumina / GPT Image），跑完人工看图再定方案。
用法：uv run --quiet --with pillow python Tools/stylized_pipeline/gen_edge_schemes.py [--run]
"""
import argparse
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).parent))
import api_client as api

OUT = pathlib.Path("/tmp/wt_edge_schemes")

BASE = (
    "Top-down three-quarter aerial view of a tabletop miniature war diorama board, Warhammer grimdark painted miniatures, "
    "matte painted wood and stone textures, warm desaturated autumn palette (olive grass, ochre dry turf, warm grey stone). "
    "The CENTER of the board is an open empty battlefield with only low grass and dirt paths, nothing on it. "
    "Along the OUTER RIM, decorative scenery is arranged into a few clearly separated CLUSTERS, never scattered evenly. "
    "Every cluster has a strict three-tier hierarchy: one TALL hero piece (a gnarled dead tree / watchtower / windmill / cliff rock) "
    "dominating, two or three MEDIUM pieces (cottage, tent, hay wagon, standing stones) leaning in at its side, "
    "and a few SMALL pieces (barrels, crates, bushes, small rocks, straw bales) tucked tightly at its foot. "
    "Each cluster is rotationally oriented so its pieces face INWARD toward the empty battlefield, like a small scene leaning toward the action. "
    "Between clusters there are LARGE EMPTY GAPS of bare grass, clearly wider than the clusters themselves. "
    "Crisp directional sunlight from upper left casting long soft shadows across the ground, deep ambient occlusion in the crevices, "
    "sculpted light and shadow on every model. No text, no labels, no UI, no watermark."
)

SCHEMES = {
    "A_few_big_scenes": (
        "Exactly FOUR large scenery clusters only, one near each long edge of the board, widely separated by empty grass. "
        "Each cluster reads as a single village-or-ruin vignette with a very strong height contrast, from tall hero piece down to tiny props."
    ),
    "B_nested_rings": (
        "Scenery clusters arranged as a loose irregular ring hugging the rim, sizes graduating from the largest clusters at the four corners "
        "down to the smallest at the mid-edges, so the rim reads as one continuous but rhythmic band with breathing gaps."
    ),
    "C_corridor_guides": (
        "Scenery clusters arranged in two mirrored flanking groups that frame a clear diagonal corridor leading into the empty battlefield, "
        "the clusters deliberately stepping progressively taller toward the outer edge so they funnel the eye inward."
    ),
    "D_hero_vignettes": (
        "Six medium-small clusters, each built around one unmistakable hero silhouette (a windmill, a dead oak, a watchtower, a ruined arch, "
        "a hay wagon, a standing-stone circle), each with tight satellites at its foot and generous empty grass between every pair."
    ),
}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--run", action="store_true", help="真正提交（不加只打印）")
    ap.add_argument("--model", default="gpt-image-2.5-sunburst")
    ap.add_argument("--only", default="", help="只跑某几个（逗号分隔的键前缀）")
    args = ap.parse_args()

    OUT.mkdir(parents=True, exist_ok=True)
    picks = [(k, v) for k, v in SCHEMES.items() if not args.only or any(k.startswith(p) for p in args.only.split(","))]
    for k, body in picks:
        path = OUT / f"{k}.png"
        prompt = f"{BASE} Composition: {body}"
        if not args.run:
            print(f"[{k}] → {path}\n    {prompt[:180]}...")
            continue
        if path.exists():
            print(f"[{k}] 已有输出，跳过（删除后重跑）")
            continue
        print(f"[{k}] 提交中…", flush=True)
        try:
            api.generate_image(api.EnvConfig(), prompt, args.model, path, size="1024x1024")
            print(f"[{k}] 完成 → {path}", flush=True)
        except Exception as e:
            # 付费请求：失败只报错，不自动重试
            print(f"[{k}] 失败（未重试）：{type(e).__name__}: {str(e)[:300]}", flush=True)
            return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
