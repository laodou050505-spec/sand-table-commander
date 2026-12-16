using System.IO;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    // Run CampaignSmoke with WT_GRASS_STUDY set to an output directory.
    // Subtract the same frame without grass to isolate motion from these meshes.
    internal static class GrassMotionStudy
    {
        public static void Capture(WarGame game, string folder)
        {
            Directory.CreateDirectory(folder);
            var grass = game.board.Find("Expedition scenery/Roadside grass").GetComponent<MeshRenderer>();
            if (!grass.enabled || !grass.sharedMaterial.shader.isSupported) throw new System.Exception("Grass missing");
            const int w = 1600, h = 1000;
            var rt = new RenderTexture(w,h,24) { antiAliasing = 2 };
            var tex = new Texture2D(w,h,TextureFormat.RGB24,false);
            var cam = new GameObject("Verge probe").AddComponent<Camera>();
            var old = RenderTexture.active;
            try
            {
                cam.enabled = false;
                cam.targetTexture = rt;
                cam.nearClipPlane = .01f;
                cam.farClipPlane = 80;
                cam.fieldOfView = 55;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                var target = game.board.TransformPoint(new Vector3(0,0,.1f));
                var offset = WTCapture.SeatEye;
                cam.transform.rotation = Quaternion.LookRotation(-offset,game.board.up);
                cam.transform.position = target+offset;
                cam.Render();
                var previous = new int[w*h];
                var delta = new int[w*h];
                // Four 0.25 pixel steps with no simulation or lighting updates.
                long count=0, energy=0, spikes=0;
                for (int step=0;step<=4;step++)
                {
                    float pitch = 2*offset.magnitude*Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad*.5f)/h;
                    cam.transform.position = target+offset+cam.transform.right*(step*.25f*pitch);
                    for (int pass=0;pass<2;pass++)
                    {
                        grass.enabled = pass==1;
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0,0,w,h),0,0);
                        if (step==0) File.WriteAllBytes(Path.Combine(folder,pass==0?"bare.png":"siege.png"),tex.EncodeToPNG());
                        var rgb = tex.GetPixels32();
                        for (int y=360;y<580;y++)
                        for (int x=615;x<985;x++)
                        {
                            int i = y*w+x;
                            int luma = (rgb[i].r*3+rgb[i].g*6+rgb[i].b)/10;
                            if (pass==0) { delta[i] = -luma; continue; }
                            delta[i] += luma;
                            int d = Mathf.Abs(delta[i]-previous[i]);
                            previous[i] = delta[i];
                            if (step==0) continue;
                            energy += d*d;
                            if (d>=12) spikes++;
                            count++;
                        }
                    }
                }
                Debug.Log($"[GrassMotion] quarter-pixel RMS={System.Math.Sqrt((double)energy/count):F3} large changes={spikes}/{count}");
                cam.transform.position = target+offset*.14f;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0);
                File.WriteAllBytes(Path.Combine(folder,"near.png"),tex.EncodeToPNG());
            }
            finally
            {
                grass.enabled = true;
                cam.targetTexture = null;
                RenderTexture.active = old;
                Object.DestroyImmediate(cam.gameObject);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }
    }
}
