"""
欧美卡通风格化资产管线统一 API 客户端：
  - 运行时自动加载 ~/Downloads/tirpoapi.env 与 ~/Downloads/.env（严禁硬编码或输出密钥）；
  - 封装 Lumina（GPT Image 2.5 等生图模型）调用；
  - 封装 Tripo OpenAPI v3/v2（上传、四视图、P2 四边面建模、Smart UV 重展烘焙、Mixamo 自动绑骨、动作重定向）。
"""
import base64
import json
import mimetypes
import os
import pathlib
import time
import urllib.error
import urllib.request
import uuid

UA = "WarTable-StylizedPipeline/1.0 (+node-fetch compatible)"


def _parse_env_file(path: pathlib.Path) -> dict:
    data = {}
    if not path.exists():
        return data
    for raw in path.read_text(encoding="utf-8", errors="ignore").splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        k, v = line.split("=", 1)
        data[k.strip()] = v.strip().strip('"').strip("'")
    return data


class EnvConfig:
    """运行期从 Downloads 目录安全加载配置。"""

    def __init__(self):
        base = _parse_env_file(pathlib.Path.home() / "Downloads" / ".env")
        tripo_override = _parse_env_file(pathlib.Path.home() / "Downloads" / "tirpoapi.env")
        self.tripo_key = tripo_override.get("TRIPO_API_KEY") or base.get("TRIPO_API_KEY", "")
        self.tripo_v3_base = (base.get("TRIPO_BASE_URL") or "https://openapi.tripo3d.ai/v3").rstrip("/")
        self.tripo_v2_base = "https://api.tripo3d.ai/v2/openapi"
        self.lumina_base = (base.get("LUMINA_BASE_URL") or "https://lumina.tripo3d.com/v1").rstrip("/")
        self.lumina_key = base.get("LUMINA_API_KEY", "")
        if not self.tripo_key:
            raise RuntimeError("未检测到 TRIPO_API_KEY，请确认 ~/Downloads/tirpoapi.env 或 ~/Downloads/.env 存在")
        if not self.lumina_key:
            raise RuntimeError("未检测到 LUMINA_API_KEY，请确认 ~/Downloads/.env 存在")


class BusyError(Exception):
    """触发限流 429，需退避等待后重试。"""
    pass


def _http_json(method: str, url: str, key: str, body: dict = None, timeout: int = 90) -> dict:
    data = json.dumps(body).encode("utf-8") if body is not None else None
    headers = {"Authorization": f"Bearer {key}", "User-Agent": UA}
    if data is not None:
        headers["Content-Type"] = "application/json"
    for attempt in range(4):
        req = urllib.request.Request(url, method=method, data=data, headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                raw = resp.read().decode("utf-8", errors="replace")
                return json.loads(raw)
        except urllib.error.HTTPError as e:
            txt = e.read().decode("utf-8", errors="replace")
            if e.code == 429 or "rate limit" in txt.lower() or "too many" in txt.lower():
                raise BusyError(f"429 限流: {txt[:180]}")
            if e.code in (500, 502, 503, 504) and attempt < 3:
                time.sleep(6 * (attempt + 1))
                continue
            raise RuntimeError(f"HTTP {e.code} {url}: {txt[:400]}")
        except Exception as e:
            if attempt < 3:
                time.sleep(5 * (attempt + 1))
                continue
            raise
    raise RuntimeError(f"HTTP retries exhausted: {url}")


def download_file(url: str, dst: pathlib.Path, retries: int = 6) -> bool:
    dst.parent.mkdir(parents=True, exist_ok=True)
    for i in range(retries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": UA})
            with urllib.request.urlopen(req, timeout=120) as resp:
                dst.write_bytes(resp.read())
            return True
        except Exception as e:
            print(f"  [下载重试 {i+1}/{retries}] {dst.name}: {str(e)[:90]}", flush=True)
            time.sleep(5)
    return False


# ---------------------------------------------------------------------------
# Lumina 生图 API（GPT Image 2.5 等）
# ---------------------------------------------------------------------------

def generate_image(cfg: EnvConfig, prompt: str, model: str, out_path: pathlib.Path, size: str = "1024x1024") -> pathlib.Path:
    """调用 Lumina OpenAI 兼容 /images/generations 接口生成 PNG 并落盘。"""
    out_path.parent.mkdir(parents=True, exist_ok=True)
    url = f"{cfg.lumina_base}/images/generations"
    body = {
        "model": model,
        "prompt": prompt,
        "n": 1,
        "size": size,
    }
    for attempt in range(4):
        try:
            res = _http_json("POST", url, cfg.lumina_key, body, timeout=180)
            items = res.get("data") or []
            if not items:
                raise RuntimeError(f"Lumina 返回空 data 字段: {str(res)[:300]}")
            first = items[0]
            if isinstance(first, dict) and first.get("b64_json"):
                out_path.write_bytes(base64.b64decode(first["b64_json"]))
                return out_path
            if isinstance(first, dict) and first.get("url"):
                if not download_file(first["url"], out_path):
                    raise RuntimeError(f"下载生成图片失败: {first['url'][:120]}")
                return out_path
            raise RuntimeError(f"未知的 Lumina 图片响应格式: {str(first)[:240]}")
        except BusyError:
            print(f"  [Lumina 429 退避] 等待 15s 重试 {out_path.name}...", flush=True)
            time.sleep(15)
        except Exception as e:
            if attempt < 3 and any(k in str(e) for k in ("timed out", "EOF", "Connection", "502", "503")):
                print(f"  [Lumina 网络重试 {attempt+1}/4] {str(e)[:120]}", flush=True)
                time.sleep(8)
                continue
            raise
    raise RuntimeError(f"多次重试后生图仍失败: {out_path.name}")


def edit_image(cfg: EnvConfig, prompt: str, model: str, image_path: pathlib.Path, out_path: pathlib.Path,
               size: str = "1024x1024", input_fidelity: str = "high") -> pathlib.Path:
    """调用 Lumina OpenAI 兼容 /images/edits（multipart：image + model/prompt/size/n），格式与映纹工坊 generate() 一致。
    付费请求：只在 429 限流（未受理、不计费）时退避重发；超时 / 5xx / 其他错误一律直接抛出，由调用方人工决定是否重跑。"""
    out_path.parent.mkdir(parents=True, exist_ok=True)
    url = f"{cfg.lumina_base}/images/edits"
    fields = {"model": model, "prompt": prompt, "size": size, "n": "1"}
    if input_fidelity:
        fields["input_fidelity"] = input_fidelity
    boundary = f"----WTBoundary{uuid.uuid4().hex}"
    parts = []
    for k, v in fields.items():
        parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode("utf-8"))
    parts.append(
        f'--{boundary}\r\nContent-Disposition: form-data; name="image"; filename="{image_path.name}"\r\n'
        f"Content-Type: image/png\r\n\r\n".encode("utf-8"))
    parts.append(image_path.read_bytes())
    parts.append(f"\r\n--{boundary}--\r\n".encode("utf-8"))
    payload = b"".join(parts)
    headers = {"Authorization": f"Bearer {cfg.lumina_key}", "User-Agent": UA,
               "Content-Type": f"multipart/form-data; boundary={boundary}"}
    for _ in range(4):
        req = urllib.request.Request(url, method="POST", data=payload, headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=420) as resp:
                res = json.loads(resp.read().decode("utf-8", errors="replace"))
        except urllib.error.HTTPError as e:
            txt = e.read().decode("utf-8", errors="replace")
            if e.code == 429 or "rate limit" in txt.lower():
                print(f"  [Lumina 429 退避] 等待 20s 再提交 {out_path.name}...", flush=True)
                time.sleep(20)
                continue
            raise RuntimeError(f"HTTP {e.code} images/edits: {txt[:400]}")
        items = res.get("data") or []
        if not items:
            raise RuntimeError(f"Lumina 返回空 data 字段: {str(res)[:300]}")
        first = items[0]
        if first.get("b64_json"):
            out_path.write_bytes(base64.b64decode(first["b64_json"]))
            return out_path
        if first.get("url") and download_file(first["url"], out_path):
            return out_path
        raise RuntimeError(f"未知的 Lumina 图片响应格式: {str(first)[:240]}")
    raise RuntimeError(f"连续限流，放弃 {out_path.name}（未计费）")


# ---------------------------------------------------------------------------
# Tripo OpenAPI v3 / v2（上传、四视图、P2、Smart UV、自动绑骨、动作重定向）
# ---------------------------------------------------------------------------

def _multipart_upload(url: str, key: str, file_path: pathlib.Path, field_name: str = "file") -> dict:
    boundary = f"----WTBoundary{uuid.uuid4().hex}"
    mime = mimetypes.guess_type(str(file_path))[0] or "image/png"
    file_bytes = file_path.read_bytes()
    parts = [
        f"--{boundary}\r\n"
        f'Content-Disposition: form-data; name="{field_name}"; filename="{file_path.name}"\r\n'
        f"Content-Type: {mime}\r\n\r\n".encode("utf-8"),
        file_bytes,
        f"\r\n--{boundary}--\r\n".encode("utf-8"),
    ]
    payload = b"".join(parts)
    headers = {
        "Authorization": f"Bearer {key}",
        "User-Agent": UA,
        "Content-Type": f"multipart/form-data; boundary={boundary}",
    }
    req = urllib.request.Request(url, method="POST", data=payload, headers=headers)
    with urllib.request.urlopen(req, timeout=120) as resp:
        return json.loads(resp.read().decode("utf-8", errors="replace"))


def tripo_upload(cfg: EnvConfig, file_path: pathlib.Path) -> str:
    """优先调用 v3 /files 上传获取 file_token（file_...），确保与 v3 generation 接口 100% 匹配。"""
    last_err = None
    for endpoint in (f"{cfg.tripo_v3_base}/files", f"{cfg.tripo_v2_base}/upload"):
        try:
            res = _multipart_upload(endpoint, cfg.tripo_key, file_path)
            data = res.get("data") or res
            tok = data.get("file_token") or data.get("image_token") or data.get("token")
            if tok:
                return tok
        except Exception as e:
            last_err = e
    raise RuntimeError(f"Tripo 上传文件失败 ({file_path.name}): {last_err}")


def tripo_v3_post(cfg: EnvConfig, path: str, body: dict) -> str:
    res = _http_json("POST", f"{cfg.tripo_v3_base}{path}", cfg.tripo_key, body)
    data = res.get("data") or res
    tid = data.get("task_id")
    if not tid:
        raise RuntimeError(f"Tripo v3 未返回 task_id ({path}): {str(res)[:280]}")
    return tid


def tripo_v2_post(cfg: EnvConfig, body: dict) -> str:
    res = _http_json("POST", f"{cfg.tripo_v2_base}/task", cfg.tripo_key, body)
    if res.get("code") not in (None, 0):
        raise RuntimeError(f"Tripo v2 报错: {res}")
    data = res.get("data") or res
    tid = data.get("task_id")
    if not tid:
        raise RuntimeError(f"Tripo v2 未返回 task_id: {str(res)[:280]}")
    return tid


def tripo_poll(cfg: EnvConfig, task_id: str) -> dict:
    """优先使用 v2 查询接口（跨 v2/v3 task_id 均通用），失败时回退 v3。"""
    for url in (f"{cfg.tripo_v2_base}/task/{task_id}", f"{cfg.tripo_v3_base}/tasks/{task_id}"):
        try:
            res = _http_json("GET", url, cfg.tripo_key, timeout=45)
            d = res.get("data") or res
            if isinstance(d, dict) and ("status" in d or "output" in d):
                return d
        except BusyError:
            raise
        except Exception:
            continue
    raise RuntimeError(f"无法查询 Tripo 任务状态: {task_id}")


def extract_model_url(output: dict) -> str:
    """兼容 Tripo v2 扁平 output 与 v3 嵌套子对象 output，精准提取 3D 模型下载链接。"""
    if not isinstance(output, dict):
        return ""
    model_keys = ("pbr_model", "model", "base_model", "model_url", "pbr_model_url", "uv_model_url", "mesh_url", "file_url")

    def _walk(node) -> str:
        if isinstance(node, dict):
            for k in model_keys:
                v = node.get(k)
                if isinstance(v, str) and v.startswith("http"):
                    return v
                if isinstance(v, dict) and isinstance(v.get("url"), str) and v["url"].startswith("http"):
                    return v["url"]
            for k, v in node.items():
                if isinstance(v, str) and v.startswith("http"):
                    low = v.split("?", 1)[0].lower()
                    if low.endswith((".glb", ".fbx", ".gltf", ".obj")):
                        return v
                elif isinstance(v, (dict, list)):
                    hit = _walk(v)
                    if hit:
                        return hit
        elif isinstance(node, list):
            for item in node:
                hit = _walk(item)
                if hit:
                    return hit
        return ""

    return _walk(output)


def extract_nested_dict(output: dict, candidate_keys: tuple) -> dict:
    """从 v2/v3 output（或嵌套一层字典）中查找指定键集合所在字典。"""
    if not isinstance(output, dict):
        return {}
    if any(k in output for k in candidate_keys):
        return output
    for v in output.values():
        if isinstance(v, dict) and any(k in v for k in candidate_keys):
            return v
    return {}
