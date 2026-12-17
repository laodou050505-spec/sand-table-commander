using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using WarTable.Campaign;

namespace WarTable.EditorTools
{
    public static class CampaignArtAudit
    {
        static readonly HashSet<string> issues = new();
        static readonly HashSet<Material> mats = new();
        static readonly HashSet<Texture> textures = new();
        static void Issue(string what) { if(issues.Add(what)) Debug.LogWarning("[ArtCheck] " + what); }
        static void Inspect(Renderer r)
        {
            if (r is SkinnedMeshRenderer sk)
            {
                if (!sk.sharedMesh) Issue("mesh "+r.name);
                if (sk.bones.Any(x=>!x)) Issue("bone "+r.name);
            }
            if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && !mf.sharedMesh) Issue("geometry "+r.name);
            foreach (var m in r.sharedMaterials)
            {
                if (!m) { Issue("material "+r.name); continue; }
                if (!mats.Add(m)) continue;
                if (!m.shader || !m.shader.isSupported || m.shader.name.Contains("InternalError")) { Issue("shader "+m.name); continue; }
                foreach (var key in m.GetTexturePropertyNames()) if(m.GetTexture(key) is Texture tex) textures.Add(tex);
                if (!AssetDatabase.Contains(m)) continue;
                var props = new SerializedObject(m).FindProperty("m_SavedProperties.m_TexEnvs");
                if (props==null) continue;
                for (int i=0;i<props.arraySize;i++)
                {
                    var slot=props.GetArrayElementAtIndex(i).FindPropertyRelative("second.m_Texture");
                    if (slot!=null && !slot.objectReferenceValue && !slot.objectReferenceEntityIdValue.Equals(default(EntityId))) Issue("texture "+AssetDatabase.GetAssetPath(m));
                }
            }
        }
        public static void Scene(string phase)
        {
            var renderers=Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Where(x=>x.enabled).ToArray();
            foreach(var r in renderers) Inspect(r);
            Debug.Log($"[ArtCheck] {phase} {renderers.Length} renderers, cumulative {mats.Count} materials, {textures.Count} textures, {issues.Count} issues");
        }
        public static bool Assets()
        {
            int models=0, clips=0;
            var guids = AssetDatabase.FindAssets("t:Prefab",new[]{"Assets/_WarTable/Prefabs/Figures"});
            foreach (var guid in guids)
            {
                var path=AssetDatabase.GUIDToAssetPath(guid);
                var p=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                // 棋子库的静态雕像（Sculpts/，12-16 丁久洋 #2）不上骨骼、不播动作：只查渲染和丢脚本
                if (p && path.Contains("/Sculpts/"))
                {
                    var still=p.GetComponentsInChildren<Renderer>(true);
                    if (still.Length==0) Issue("empty "+path);
                    foreach(var r in still) Inspect(r);
                    foreach(var t in p.GetComponentsInChildren<Transform>(true))
                        if(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)>0) Issue("script "+path);
                    continue;
                }
                if (!p || !p.TryGetComponent<FigureRig>(out var rig) || !rig.rider || !rig.figure) { Issue("rig "+path); continue; }
                models++;
                var renderers=p.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length==0) Issue("empty "+path);
                foreach(var r in renderers) Inspect(r);
                foreach(var t in p.GetComponentsInChildren<Transform>(true))
                    if(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)>0) Issue("script "+path);
                var era = path.Split('/').Length==6 ? path.Split('/')[4].ToLowerInvariant() : null;
                foreach(var name in FigureClipAudit.Used(p.name,era).Keys)
                {
                    var clip=rig.rider.Get(name);
                    if (!clip || clip.length<=0) Issue("clip "+path+" "+name);
                    else clips++;
                }
            }
            foreach(var id in CampaignMap.Troops)
                foreach(var key in new[]{"troop_"+id,"L_troop_"+id+"_zh","L_troop_"+id+"_en"})
                    if(!CampaignArt.Has(key)) Issue("atlas "+key);
            Debug.Log($"[ArtCheck] {models} models, {clips} clip bindings, {mats.Count} materials, {textures.Count} textures, {issues.Count} issues");
            return models > 0 && issues.Count == 0;
        }
    }
}
