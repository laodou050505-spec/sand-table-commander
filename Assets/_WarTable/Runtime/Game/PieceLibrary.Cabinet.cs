using System.Collections.Generic;
using UnityEngine;
using WarTable.Campaign;

namespace WarTable.Game
{
    /// <summary>
    /// 棋子库·皇家战棋博物馆典藏展柜与子流程专属舞台（暗胡桃木 × 皇家深靛蓝天鹅绒 × 古铜鎏金 × 星象日轮背衬）。
    /// 负责：
    /// 1. 主展柜建筑建模（三级绒面展阶、古铜双线压边、内嵌暖金柜灯、左右古典车削立柱与球冠、冠冕门楣顶檐、18 格铜箍蓝绒星环展座、古铜铭牌托框）；
    /// 2. 展厅空间氛围（与主封面同源的柔和深海靛蓝压暗球罩、展柜背板星象日轮金丝光环、子流程焦外压暗柔纱）；
    /// 3. 子流程前景专属舞台（上传图片·鎏金大师锻造画架 / 兑换手办卡·星象全息召唤扫描仪 / 细看·典藏鎏金绒面转台）。
    /// </summary>
    public partial class PieceLibrary
    {
        // —— 派生材质与氛围组件
        Material cabinetWalnut, cabinetBrass, velvetMat, slotVelvetMat;
        Material dimmerMat, stageVeilMat, backHaloMat, backGlowMat, stageHaloMat, stageGlowMat, ledMat, ledGlowMat, crestMat, slotRingMat;
        MeshRenderer dimmerR, stageVeilR, backHaloR, backGlowR, stageHaloR, stageGlowR;
        Transform dimmerDome, backHaloT, stageHaloT, stageGlowT, forgeStage, importStage, importRingOuter, importRingInner;
        Transform bBackFrame, bForgeFrame, bImportFrame, bScanFrame, hdrFrame;
        float stageFocus, forgeStageK, importStageK;

        static readonly Color VelvetIndigo = new Color(0.085f, 0.135f, 0.255f, 1f);
        static readonly Color VelvetDeep = new Color(0.062f, 0.102f, 0.198f, 1f);
        static readonly Color WarmBrass = new Color(0.58f, 0.42f, 0.19f, 1f);
        static readonly Color WarmLed = new Color(1.0f, 0.85f, 0.56f, 0.92f);
        static readonly Color WarmGlowCol = new Color(1.0f, 0.74f, 0.36f, 0.24f);
        static readonly Color ForgeMintGlow = new Color(0.45f, 0.92f, 0.68f, 0.30f);

        // ================================================================ 材质与程序贴图

        /// <summary>初始化皇家展柜全部材质（均基于项目现有 Shader 派生，确保真机变体 100% 完整）。</summary>
        void EnsureCabinetMaterials()
        {
            if (cabinetWalnut) return;

            // 1. 深焙胡桃木：比原版略深更温润，显出高端古董展柜的油润木感
            cabinetWalnut = new Material(walnut) { name = "M_CabWalnut" };
            cabinetWalnut.SetColor("_BaseColor", new Color(0.68f, 0.58f, 0.49f, 1f));
            if (cabinetWalnut.HasProperty("_Gloss")) cabinetWalnut.SetFloat("_Gloss", 0.24f);
            if (cabinetWalnut.HasProperty("_GlossSize")) cabinetWalnut.SetFloat("_GlossSize", 38f);
            if (cabinetWalnut.HasProperty("_RimStrength")) cabinetWalnut.SetFloat("_RimStrength", 0.22f);
            if (cabinetWalnut.HasProperty("_ShadowColor")) cabinetWalnut.SetColor("_ShadowColor", new Color(0.16f, 0.16f, 0.24f, 1f));

            // 2. 古铜鎏金：优先继承 M_Brass，提亮金属暖金光泽与高光边缘
            var brassSrc = brass ? brass : walnut;
            cabinetBrass = new Material(brassSrc) { name = "M_CabBrass" };
            cabinetBrass.SetTexture("_BaseMap", Texture2D.whiteTexture);
            cabinetBrass.SetColor("_BaseColor", WarmBrass);
            if (cabinetBrass.HasProperty("_UseVertexColor")) cabinetBrass.SetFloat("_UseVertexColor", 0f);
            if (cabinetBrass.HasProperty("_Desat")) cabinetBrass.SetFloat("_Desat", 0f);
            if (cabinetBrass.HasProperty("_Gloss")) cabinetBrass.SetFloat("_Gloss", 0.74f);
            if (cabinetBrass.HasProperty("_GlossSize")) cabinetBrass.SetFloat("_GlossSize", 58f);
            if (cabinetBrass.HasProperty("_RimPower")) cabinetBrass.SetFloat("_RimPower", 2.4f);
            if (cabinetBrass.HasProperty("_RimStrength")) cabinetBrass.SetFloat("_RimStrength", 0.36f);
            if (cabinetBrass.HasProperty("_RimColor")) cabinetBrass.SetColor("_RimColor", new Color(0.98f, 0.82f, 0.48f, 1f));
            if (cabinetBrass.HasProperty("_ShadowColor")) cabinetBrass.SetColor("_ShadowColor", new Color(0.14f, 0.10f, 0.05f, 1f));

            // 3. 皇家深靛蓝天鹅绒（展阶垫面 + 背板镶板）
            var vTex = VelvetTexture();
            velvetMat = new Material(walnut) { name = "M_CabVelvet" };
            velvetMat.SetTexture("_BaseMap", vTex);
            velvetMat.SetTextureScale("_BaseMap", new Vector2(12f, 12f));
            velvetMat.SetColor("_BaseColor", VelvetIndigo);
            if (velvetMat.HasProperty("_UseVertexColor")) velvetMat.SetFloat("_UseVertexColor", 0f);
            if (velvetMat.HasProperty("_Desat")) velvetMat.SetFloat("_Desat", 0f);
            if (velvetMat.HasProperty("_Gloss")) velvetMat.SetFloat("_Gloss", 0.06f);
            if (velvetMat.HasProperty("_Sheen")) velvetMat.SetFloat("_Sheen", 0.45f);
            if (velvetMat.HasProperty("_SheenColor")) velvetMat.SetColor("_SheenColor", new Color(0.42f, 0.60f, 0.94f, 1f));
            if (velvetMat.HasProperty("_RimStrength")) velvetMat.SetFloat("_RimStrength", 0.28f);
            if (velvetMat.HasProperty("_RimColor")) velvetMat.SetColor("_RimColor", new Color(0.38f, 0.54f, 0.88f, 1f));
            if (velvetMat.HasProperty("_ShadowColor")) velvetMat.SetColor("_ShadowColor", new Color(0.05f, 0.08f, 0.16f, 1f));

            // 4. 展位圆盘专属深蓝绒垫
            slotVelvetMat = new Material(velvetMat) { name = "M_SlotVelvet" };
            slotVelvetMat.SetColor("_BaseColor", VelvetDeep);

            // 5. 展厅空间氛围与光晕材质（WarTable/CoverUnlit，双眼立体渲染原生支持）
            var unlit = Shader.Find("WarTable/CoverUnlit");
            dimmerMat = MakeUnlit(unlit, "M_CabDimmer", Texture2D.whiteTexture, new Color(0.018f, 0.028f, 0.055f, 0f), 2990, additive: false, cull: 1, alphaMode: true);
            stageVeilMat = MakeUnlit(unlit, "M_CabStageVeil", RadialVeilTexture(), new Color(0.022f, 0.036f, 0.072f, 0f), 2996, additive: false, cull: 0);

            var haloT = haloTex ? haloTex : FallbackAstrolabeTexture();
            var glowT = RadialGlowTexture();
            backHaloMat = MakeUnlit(unlit, "M_CabBackHalo", haloT, new Color(1.0f, 0.84f, 0.48f, 0.36f), 2992, additive: true, cull: 0);
            backGlowMat = MakeUnlit(unlit, "M_CabBackGlow", glowT, WarmGlowCol, 2991, additive: true, cull: 0);
            stageHaloMat = MakeUnlit(unlit, "M_CabStageHalo", haloT, new Color(1.0f, 0.84f, 0.48f, 0f), 2998, additive: true, cull: 0);
            stageGlowMat = MakeUnlit(unlit, "M_CabStageGlow", glowT, new Color(1.0f, 0.76f, 0.38f, 0f), 2997, additive: true, cull: 0);

            ledMat = MakeUnlit(unlit, "M_CabLed", Texture2D.whiteTexture, WarmLed, 2995, additive: false, cull: 0);
            ledGlowMat = MakeUnlit(unlit, "M_CabLedGlow", SoftBarGlowTexture(), new Color(1.0f, 0.78f, 0.42f, 0.34f), 2994, additive: true, cull: 0);
            crestMat = MakeUnlit(unlit, "M_CabCrest", sunTex ? sunTex : haloT, new Color(0.95f, 0.78f, 0.42f, 0.18f), 2993, additive: true, cull: 0);
            slotRingMat = MakeUnlit(unlit, "M_CabSlotRing", SlotEmblemTexture(), new Color(0.96f, 0.78f, 0.42f, 0.62f), 2994, additive: true, cull: 0);
        }

        static Material MakeUnlit(Shader sh, string name, Texture2D tex, Color col, int queue, bool additive, int cull, bool alphaMode = false)
        {
            var m = new Material(sh) { name = name, renderQueue = queue };
            m.SetTexture("_BaseMap", tex ? tex : Texture2D.whiteTexture);
            m.SetColor("_BaseColor", col);
            m.SetFloat("_Cull", cull);
            m.SetFloat("_SrcBlend", 5f);                  // SrcAlpha
            m.SetFloat("_DstBlend", additive ? 1f : 10f); // One / OneMinusSrcAlpha
            m.SetFloat("_SrcBlendA", alphaMode ? 1f : 0f);
            m.SetFloat("_DstBlendA", alphaMode ? 10f : 1f);
            return m;
        }

        // ================================================================ 展柜主体建筑

        /// <summary>搭建皇家战棋博物馆典藏主展柜、空间氛围球罩、星象日轮背衬与 18 格鎏金蓝绒底座。</summary>
        void BuildCabinet(float W)
        {
            EnsureCabinetMaterials();

            // —— 1. 柔和深海靛蓝展厅氛围球罩（编辑器压住亮蓝天，头显自适应保留真实房间轮廓）
            dimmerDome = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            dimmerDome.name = "DimmerDome";
            dimmerDome.SetParent(face, false);
            dimmerDome.localPosition = Vector3.zero;
            dimmerDome.localScale = Vector3.one * 8.5f;
            var dc = dimmerDome.GetComponent<Collider>(); if (dc) Destroy(dc);
            dimmerR = dimmerDome.GetComponent<MeshRenderer>();
            dimmerR.sharedMaterial = dimmerMat;
            dimmerR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            dimmerR.receiveShadows = false;

            // —— 2. 展柜背后旋转星象日轮 & 暖金柔焦背光（完整圆弧落入视域，不顶边裁切）
            backHaloT = MakeOverlayQuad(shelfRoot, "BackHalo", backHaloMat, new Vector3(0f, BoardH * 0.56f, Depth + 0.055f), new Vector2(0.76f, 0.76f), out backHaloR);
            MakeOverlayQuad(shelfRoot, "BackGlow", backGlowMat, new Vector3(0f, BoardH * 0.52f, Depth + 0.062f), new Vector2(1.08f, 0.90f), out backGlowR);

            // —— 3. 展柜内柔和暖金补光（第 3 盏 SculptLayer 灯，与冷暖双主灯共同照亮胡桃木、天鹅绒和古铜高光）
            SculptLight("CabinetWarmFill", new Vector3(0.04f, BoardH + 0.34f, -0.34f), new Color(1.0f, 0.84f, 0.56f), 0.58f, 88f);

            // —— 4. 三级胡桃木主体 + 皇家靛蓝天鹅绒垫面 + 古铜双线鎏金压边 + 暖金内嵌槽灯
            Box(shelfRoot, cabinetWalnut, new Vector3(0f, BaseH * 0.5f, Depth * 0.5f), new Vector3(W, BaseH, Depth), 0.004f, "Step0");
            for (int i = 1; i < Rows; i++)
            {
                float z0 = i * StepD, y0 = BaseH + (i - 1) * StepH;
                Box(shelfRoot, cabinetWalnut, new Vector3(0f, y0 + StepH * 0.5f, (z0 + Depth) * 0.5f), new Vector3(W, StepH, Depth - z0), 0.004f, "Step" + i);
            }

            for (int i = 0; i < Rows; i++)
            {
                float top = BaseH + i * StepH;
                float zFront = i * StepD;
                float padD = (i == Rows - 1 ? Depth - zFront : StepD) - 0.012f;
                float padZ = zFront + 0.006f + padD * 0.5f;

                // 皇家深靛蓝天鹅绒阶梯垫面（微高 1.5mm，衬托古铜底座与手办）
                Box(shelfRoot, velvetMat, new Vector3(0f, top + 0.0004f, padZ), new Vector3(W - 0.016f, 0.0022f, padD), 0.0008f, "VelvetPad" + i);

                // 前沿古铜双线鎏金包边（主凸边 + 下细金线）
                Box(shelfRoot, cabinetBrass, new Vector3(0f, top - 0.0025f, zFront - 0.0018f), new Vector3(W + 0.008f, 0.0055f, 0.007f), 0.0016f, "BrassLip" + i);
                Box(shelfRoot, cabinetBrass, new Vector3(0f, top - 0.0115f, zFront - 0.0008f), new Vector3(W + 0.004f, 0.0024f, 0.004f), 0.0008f, "BrassLine" + i);

                // 第 1 / 2 级台阶前沿暗藏内嵌暖金柜灯 + 柔光洗亮下一级蓝绒
                if (i > 0)
                {
                    MakeOverlayQuad(shelfRoot, "LedCore" + i, ledMat, new Vector3(0f, top - 0.0072f, zFront - 0.0026f), new Vector2(W - 0.028f, 0.0024f), out _);
                    MakeOverlayQuad(shelfRoot, "LedHalo" + i, ledGlowMat, new Vector3(0f, top - 0.015f, zFront - 0.0032f), new Vector2(W - 0.01f, 0.024f), out _);
                }
            }

            // 底座最下沿古铜厚托脚线 + 四角古铜包角
            Box(shelfRoot, cabinetBrass, new Vector3(0f, 0.0032f, -0.0022f), new Vector3(W + 0.014f, 0.0065f, 0.008f), 0.0018f, "BrassPlinthBase");
            for (int s = -1; s <= 1; s += 2)
            {
                // 左右雕花底座护脚
                Box(shelfRoot, cabinetWalnut, new Vector3(s * (W * 0.5f + 0.016f), 0.014f, 0.022f), new Vector3(0.030f, 0.028f, 0.056f), 0.003f, "Foot" + s);
                Box(shelfRoot, cabinetBrass, new Vector3(s * (W * 0.5f + 0.016f), 0.004f, 0.022f), new Vector3(0.034f, 0.008f, 0.060f), 0.002f, "FootCap" + s);
            }

            // —— 5. 两侧阶梯胡桃木护栏 + 古铜压顶线 + 前角古典小立柱
            var newelProf = new[]
            {
                new Vector2(0f, 0f), new Vector2(0.013f, 0f), new Vector2(0.0135f, 0.006f), new Vector2(0.010f, 0.010f),
                new Vector2(0.009f, 0.050f), new Vector2(0.012f, 0.056f), new Vector2(0.008f, 0.062f),
                new Vector2(0.0115f, 0.070f), new Vector2(0.0085f, 0.078f), new Vector2(0.003f, 0.082f), new Vector2(0f, 0.083f)
            };
            var newelMesh = Lathe(newelProf, 20);
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < Rows; i++)
                {
                    float z0 = i * StepD, y0 = i == 0 ? 0f : BaseH + (i - 1) * StepH, y1 = BaseH + i * StepH + 0.014f;
                    float cx = s * (W * 0.5f + 0.009f);
                    Box(shelfRoot, cabinetWalnut, new Vector3(cx, (y0 + y1) * 0.5f, (z0 + Depth) * 0.5f), new Vector3(0.018f, y1 - y0, Depth - z0), 0.003f, "Cheek" + i);
                    // 护栏顶面古铜压条
                    Box(shelfRoot, cabinetBrass, new Vector3(cx, y1 + 0.0018f, (z0 + Depth) * 0.5f), new Vector3(0.021f, 0.004f, Depth - z0 + 0.004f), 0.0012f, "CheekBrass" + i);
                    // 阶梯拐角古铜角扣
                    Box(shelfRoot, cabinetBrass, new Vector3(cx, y1 - 0.004f, z0 - 0.001f), new Vector3(0.022f, 0.010f, 0.006f), 0.0015f, "CheekCorner" + i);
                }
                // 前角车削古铜栏杆柱头
                var nw = MeshObj(shelfRoot, newelMesh, cabinetBrass, "FrontNewel" + s);
                nw.localPosition = new Vector3(s * (W * 0.5f + 0.011f), 0f, -0.004f);
            }

            // —— 6. 雕花天鹅绒背板 + 古铜内金线框 + 暗金星象太阳徽纹
            Box(shelfRoot, cabinetWalnut, new Vector3(0f, BoardH * 0.5f, Depth + 0.010f), new Vector3(W + 0.044f, BoardH, 0.020f), 0.004f, "Back");
            float backVisY0 = BaseH + (Rows - 1) * StepH;
            float backVisH = BoardH - backVisY0 - 0.012f;
            float backVisCy = backVisY0 + backVisH * 0.5f + 0.004f;
            // 内嵌皇家深靛蓝天鹅绒背板面
            Box(shelfRoot, velvetMat, new Vector3(0f, backVisCy, Depth - 0.001f), new Vector3(W - 0.016f, backVisH, 0.004f), 0.001f, "BackVelvet");
            // 天鹅绒四周精细古铜内金框
            float frameW = W - 0.024f, frameH = backVisH - 0.010f;
            Box(shelfRoot, cabinetBrass, new Vector3(0f, backVisCy + frameH * 0.5f, Depth - 0.0032f), new Vector3(frameW + 0.004f, 0.0032f, 0.003f), 0.0008f, "BackTrimT");
            Box(shelfRoot, cabinetBrass, new Vector3(0f, backVisCy - frameH * 0.5f, Depth - 0.0032f), new Vector3(frameW + 0.004f, 0.0032f, 0.003f), 0.0008f, "BackTrimB");
            for (int s = -1; s <= 1; s += 2)
                Box(shelfRoot, cabinetBrass, new Vector3(s * frameW * 0.5f, backVisCy, Depth - 0.0032f), new Vector3(0.0032f, frameH, 0.003f), 0.0008f, "BackTrimS" + s);
            // 背板天鹅绒中央暗金星象太阳暗纹
            MakeOverlayQuad(shelfRoot, "BackCrest", crestMat, new Vector3(0f, backVisCy + 0.004f, Depth - 0.0038f), new Vector2(backVisH * 1.18f, backVisH * 1.18f), out _);
            // 顶檐内藏暖金下照洗墙灯带
            MakeOverlayQuad(shelfRoot, "TopLedCore", ledMat, new Vector3(0f, BoardH - 0.004f, Depth - 0.006f), new Vector2(W - 0.03f, 0.0028f), out _);
            MakeOverlayQuad(shelfRoot, "TopLedHalo", ledGlowMat, new Vector3(0f, BoardH - 0.020f, Depth - 0.0055f), new Vector2(W, 0.036f), out _);

            // —— 7. 左右古典展柜大立柱（车削柱础 + 胡桃木柱身 + 车削古铜柱环与科林斯阶梯柱头 + 鎏金球冠）
            float colH = BoardH + 0.016f;
            var colCapProf = new[]
            {
                new Vector2(0f, 0f), new Vector2(0.018f, 0f), new Vector2(0.019f, 0.005f), new Vector2(0.015f, 0.010f),
                new Vector2(0.012f, 0.016f), new Vector2(0.0155f, 0.024f), new Vector2(0.0195f, 0.032f),
                new Vector2(0.013f, 0.036f), new Vector2(0.0165f, 0.044f), new Vector2(0.012f, 0.054f),
                new Vector2(0.004f, 0.060f), new Vector2(0f, 0.062f)
            };
            var colBaseProf = new[]
            {
                new Vector2(0f, 0f), new Vector2(0.020f, 0f), new Vector2(0.021f, 0.008f), new Vector2(0.017f, 0.015f),
                new Vector2(0.014f, 0.022f), new Vector2(0.016f, 0.028f), new Vector2(0.012f, 0.034f), new Vector2(0f, 0.034f)
            };
            var colCapMesh = Lathe(colCapProf, 24);
            var colBaseMesh = Lathe(colBaseProf, 24);
            for (int s = -1; s <= 1; s += 2)
            {
                float px = s * (W * 0.5f + 0.026f);
                float pz = Depth + 0.002f;
                Box(shelfRoot, cabinetWalnut, new Vector3(px, colH * 0.5f, pz), new Vector3(0.022f, colH, 0.022f), 0.004f, "PilasterBody" + s);
                // 柱身前中线一道古铜细嵌条
                Box(shelfRoot, cabinetBrass, new Vector3(px, colH * 0.5f, pz - 0.0115f), new Vector3(0.005f, colH - 0.05f, 0.003f), 0.001f, "PilasterFlute" + s);
                var cb = MeshObj(shelfRoot, colBaseMesh, cabinetBrass, "PilasterBase" + s); cb.localPosition = new Vector3(px, 0f, pz);
                var cc = MeshObj(shelfRoot, colCapMesh, cabinetBrass, "PilasterFinial" + s); cc.localPosition = new Vector3(px, colH - 0.004f, pz);
            }

            // —— 8. 皇家冠冕式三级外挑顶檐（Crown Cornice）+ 中央门楣匾座（Crest Pediment）
            Box(shelfRoot, cabinetBrass, new Vector3(0f, BoardH + 0.003f, Depth + 0.002f), new Vector3(W + 0.068f, 0.007f, 0.030f), 0.002f, "CorniceTrim1");
            Box(shelfRoot, cabinetWalnut, new Vector3(0f, BoardH + 0.012f, Depth + 0.001f), new Vector3(W + 0.078f, 0.013f, 0.036f), 0.003f, "CorniceBody");
            Box(shelfRoot, cabinetBrass, new Vector3(0f, BoardH + 0.0205f, Depth - 0.001f), new Vector3(W + 0.088f, 0.0055f, 0.042f), 0.0018f, "CorniceCap");

            // 中央「棋子库」门楣雕花匾座（托住居中大匾）
            Box(shelfRoot, cabinetWalnut, new Vector3(0f, BoardH + 0.040f, Depth + 0.003f), new Vector3(0.268f, 0.046f, 0.024f), 0.004f, "PedimentBody");
            Box(shelfRoot, cabinetBrass, new Vector3(0f, BoardH + 0.065f, Depth + 0.001f), new Vector3(0.284f, 0.0065f, 0.030f), 0.002f, "PedimentCrown");
            Box(shelfRoot, cabinetBrass, new Vector3(0f, BoardH + 0.071f, Depth + 0.001f), new Vector3(0.160f, 0.0055f, 0.026f), 0.0018f, "PedimentCrest");
            // 门楣下方金丝卷草纹分割线
            if (ruleTex)
            {
                var ruleMat = MakeUnlit(Shader.Find("WarTable/CoverUnlit"), "M_CabRule", ruleTex, new Color(0.96f, 0.80f, 0.44f, 0.78f), 2995, additive: false, cull: 0);
                MakeOverlayQuad(shelfRoot, "PedimentRule", ruleMat, new Vector3(0f, BoardH + 0.012f, Depth - 0.0185f), new Vector2(0.24f, 0.014f), out _);
            }

            // —— 9. 18 格典藏展座（车削深木底座 + 宽厚古铜双环外箍 + 蓝绒顶垫 + 暗金星环刻纹）
            plinthMesh = Lathe(new[]
            {
                new Vector2(0f, 0f), new Vector2(0.0285f, 0f), new Vector2(0.0295f, 0.0018f),
                new Vector2(0.0272f, 0.0046f), new Vector2(0.0258f, PlinthH), new Vector2(0f, PlinthH)
            }, 36);
            rimMesh = Lathe(new[]
            {
                new Vector2(0.0280f, 0.0005f), new Vector2(0.0304f, 0.0015f), new Vector2(0.0304f, 0.0032f),
                new Vector2(0.0280f, 0.0042f), new Vector2(0.0274f, 0.0058f), new Vector2(0.0262f, PlinthH + 0.0003f),
                new Vector2(0.0246f, PlinthH + 0.0003f)
            }, 36);
            var velvetCapMesh = Lathe(new[]
            {
                new Vector2(0f, PlinthH - 0.0002f), new Vector2(0.0242f, PlinthH - 0.0002f),
                new Vector2(0.0240f, PlinthH + 0.0006f), new Vector2(0f, PlinthH + 0.0006f)
            }, 32);

            for (int c = 0; c < 6; c++)
                for (int s = 0; s < Rows; s++)
                {
                    var at = SlotPos(c, s);
                    var pl = MeshObj(shelfRoot, plinthMesh, cabinetWalnut, "Plinth"); pl.localPosition = at - Vector3.up * PlinthH; pl.localScale = new Vector3(PlinthK, 1f, PlinthK);
                    var rim = MeshObj(shelfRoot, rimMesh, cabinetBrass, "PlinthRim"); rim.localPosition = at - Vector3.up * PlinthH; rim.localScale = new Vector3(PlinthK, 1f, PlinthK);
                    var cap = MeshObj(shelfRoot, velvetCapMesh, slotVelvetMat, "PlinthVelvet"); cap.localPosition = at - Vector3.up * PlinthH; cap.localScale = new Vector3(PlinthK, 1f, PlinthK);
                    // 空展位表面的暗金星象微刻环（空着也是精致典藏展位）
                    var rg = MakeOverlayQuad(shelfRoot, "PlinthEmblem", slotRingMat, at + Vector3.up * 0.0011f, new Vector2(0.056f, 0.056f), out _);
                    rg.localRotation = Quaternion.Euler(90f, 0f, 0f);
                }

            // —— 10. 底座前沿 6 块古铜斜边职业铭牌托框（留出上下优雅木边距，工整精装）
            for (int c = 0; c < 6; c++)
            {
                float x = ColX(c), y = BaseH * 0.5f;
                Box(shelfRoot, cabinetBrass, new Vector3(x, y, -0.0022f), new Vector3(0.068f, 0.027f, 0.0040f), 0.0011f, "RolePlate" + c);
                Box(shelfRoot, cabinetWalnut, new Vector3(x, y, -0.0035f), new Vector3(0.061f, 0.022f, 0.0025f), 0.0008f, "RoleInset" + c);
                for (int sx = -1; sx <= 1; sx += 2)
                    Box(shelfRoot, cabinetBrass, new Vector3(x + sx * 0.030f, y, -0.0043f), new Vector3(0.0030f, 0.0030f, 0.0022f), 0.0008f, "RoleRivet");
            }
        }

        /// <summary>搭建豪华典藏细看转台、展牌、以及子流程前景舞台（焦外幕纱 + 星象光环 + 鎏金锻造画架 + 星象召唤扫描仪）。</summary>
        void BuildStages()
        {
            // —— 1. 典藏级细看转台：双层车削深木 + 古铜鎏金雕花厚箍 + 顶面皇家靛蓝天鹅绒 + 外环暖金星光圈
            ttMesh = Lathe(new[]
            {
                new Vector2(0f, -0.034f), new Vector2(0.028f, -0.034f), new Vector2(0.032f, -0.029f),
                new Vector2(0.020f, -0.023f), new Vector2(0.015f, -0.011f), new Vector2(0.042f, -0.008f),
                new Vector2(0.062f, -0.005f), new Vector2(0.064f, -0.0012f), new Vector2(0.060f, 0f), new Vector2(0f, 0f)
            }, 48);
            ttRimMesh = Lathe(new[]
            {
                new Vector2(0.061f, -0.0060f), new Vector2(0.0665f, -0.0044f), new Vector2(0.0665f, -0.0012f),
                new Vector2(0.061f, 0.0004f), new Vector2(0.056f, 0.0004f)
            }, 48);
            var ttVelvetMesh = Lathe(new[]
            {
                new Vector2(0f, -0.0002f), new Vector2(0.056f, -0.0002f), new Vector2(0.0555f, 0.0008f), new Vector2(0f, 0.0008f)
            }, 40);
            var ttFootRing = Lathe(new[]
            {
                new Vector2(0.027f, -0.0345f), new Vector2(0.0335f, -0.0315f), new Vector2(0.0335f, -0.028f), new Vector2(0.027f, -0.0265f)
            }, 36);

            turntable = new GameObject("Turntable").transform; turntable.SetParent(face, false);
            turntable.localPosition = new Vector3(0f, TTy, TTz);
            MeshObj(turntable, ttMesh, cabinetWalnut, "Disc");
            MeshObj(turntable, ttRimMesh, cabinetBrass, "Rim");
            MeshObj(turntable, ttFootRing, cabinetBrass, "FootRim");
            MeshObj(turntable, ttVelvetMesh, velvetMat, "Velvet");
            var ttEmblem = MakeOverlayQuad(turntable, "TtEmblem", slotRingMat, new Vector3(0f, 0.0014f, 0f), new Vector2(0.118f, 0.118f), out _);
            ttEmblem.localRotation = Quaternion.Euler(90f, 0f, 0f);
            turntable.localScale = Vector3.zero;

            // —— 2. 典藏展牌（胡桃木 + 古铜鎏金双轨压条 + 四角铜铆钉）
            plaque = new GameObject("Plaque").transform; plaque.SetParent(face, false);
            plaque.localPosition = PlaquePos; plaque.localRotation = Quaternion.Euler(18f, 0f, 0f);
            Box(plaque, cabinetWalnut, new Vector3(0f, 0f, 0.004f), new Vector3(0.304f, 0.056f, 0.009f), 0.0024f, "Board");
            Box(plaque, cabinetBrass, new Vector3(0f, 0.029f, 0.004f), new Vector3(0.310f, 0.0052f, 0.012f), 0.0015f, "Rail");
            Box(plaque, cabinetBrass, new Vector3(0f, -0.029f, 0.004f), new Vector3(0.310f, 0.0042f, 0.011f), 0.0012f, "RailLow");
            Box(plaque, cabinetBrass, new Vector3(0f, -0.008f, 0.038f), new Vector3(0.011f, 0.0055f, 0.062f), 0.0015f, "Bracket");
            for (int sx = -1; sx <= 1; sx += 2)
                Box(plaque, cabinetBrass, new Vector3(sx * 0.148f, 0f, 0.004f), new Vector3(0.0048f, 0.056f, 0.010f), 0.0012f, "SideBar" + sx);
            plaque.localScale = Vector3.zero;

            // —— 3. 子流程焦外柔纱（隔开退后微缩的主柜，彻底终结“对着空楼梯操作”）+ 前景舞台星象日轮光环
            MakeOverlayQuad(face, "StageVeil", stageVeilMat, new Vector3(0f, 0.19f, -0.028f), new Vector2(1.36f, 0.92f), out stageVeilR);
            stageGlowT = MakeOverlayQuad(face, "StageGlow", stageGlowMat, new Vector3(0f, FloatPos.y - 0.008f, TTz + 0.048f), new Vector2(0.52f, 0.52f), out stageGlowR);
            stageHaloT = MakeOverlayQuad(face, "StageHalo", stageHaloMat, new Vector3(0f, FloatPos.y - 0.008f, TTz + 0.040f), new Vector2(0.39f, 0.39f), out stageHaloR);

            // —— 4. 上传图片专属 · 鎏金大师锻造画架（围绕 bPhoto 中心点构建）
            forgeStage = new GameObject("ForgeStage").transform; forgeStage.SetParent(face, false);
            var photoC = ForgePhotoPos;
            float fw = 0.146f, fh = 0.146f, bar = 0.013f;
            // 天鹅绒画框底托 + 胡桃木雕花四边框 + 内圈古铜鎏金线 + 四角古铜菱形角花 + 顶冠徽饰
            Box(forgeStage, velvetMat, photoC + new Vector3(0f, 0f, 0.008f), new Vector3(fw - 0.008f, fh - 0.008f, 0.006f), 0.0015f, "EaselVelvet");
            Box(forgeStage, cabinetWalnut, photoC + new Vector3(0f, fh * 0.5f, 0.004f), new Vector3(fw + bar, bar, 0.014f), 0.0025f, "FrameT");
            Box(forgeStage, cabinetWalnut, photoC + new Vector3(0f, -fh * 0.5f, 0.004f), new Vector3(fw + bar, bar, 0.014f), 0.0025f, "FrameB");
            Box(forgeStage, cabinetWalnut, photoC + new Vector3(-fw * 0.5f, 0f, 0.004f), new Vector3(bar, fh, 0.014f), 0.0025f, "FrameL");
            Box(forgeStage, cabinetWalnut, photoC + new Vector3(fw * 0.5f, 0f, 0.004f), new Vector3(bar, fh, 0.014f), 0.0025f, "FrameR");
            // 内外双古铜金边
            Box(forgeStage, cabinetBrass, photoC + new Vector3(0f, fh * 0.5f - 0.007f, 0.001f), new Vector3(fw - 0.002f, 0.0036f, 0.012f), 0.001f, "InnerGoldT");
            Box(forgeStage, cabinetBrass, photoC + new Vector3(0f, -fh * 0.5f + 0.007f, 0.001f), new Vector3(fw - 0.002f, 0.0036f, 0.012f), 0.001f, "InnerGoldB");
            Box(forgeStage, cabinetBrass, photoC + new Vector3(-fw * 0.5f + 0.007f, 0f, 0.001f), new Vector3(0.0036f, fh - 0.012f, 0.012f), 0.001f, "InnerGoldL");
            Box(forgeStage, cabinetBrass, photoC + new Vector3(fw * 0.5f - 0.007f, 0f, 0.001f), new Vector3(0.0036f, fh - 0.012f, 0.012f), 0.001f, "InnerGoldR");
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    Box(forgeStage, cabinetBrass, photoC + new Vector3(sx * (fw * 0.5f + 0.002f), sy * (fh * 0.5f + 0.002f), 0.002f), new Vector3(0.018f, 0.018f, 0.017f), 0.003f, "Corner");
            // 画框顶冠古铜饰件
            Box(forgeStage, cabinetBrass, photoC + new Vector3(0f, fh * 0.5f + 0.011f, 0.003f), new Vector3(0.056f, 0.009f, 0.014f), 0.0025f, "FrameCrest1");
            Box(forgeStage, cabinetBrass, photoC + new Vector3(0f, fh * 0.5f + 0.018f, 0.003f), new Vector3(0.024f, 0.008f, 0.012f), 0.002f, "FrameCrest2");
            // 下方连接立柱 + 古铜斜倾铭牌托台（精准托住 forgeTip）
            var tipC = ForgeTipPos;
            for (int sx = -1; sx <= 1; sx += 2)
                Box(forgeStage, cabinetBrass, new Vector3(photoC.x + sx * 0.044f, (photoC.y - fh * 0.5f + tipC.y) * 0.5f, photoC.z + 0.006f), new Vector3(0.006f, Mathf.Abs(photoC.y - fh * 0.5f - tipC.y) + 0.008f, 0.006f), 0.0015f, "EaselStrut");
            Box(forgeStage, cabinetWalnut, tipC + new Vector3(0f, 0f, 0.006f), new Vector3(0.188f, 0.036f, 0.009f), 0.0024f, "TipBoard");
            Box(forgeStage, cabinetBrass, tipC + new Vector3(0f, 0.019f, 0.005f), new Vector3(0.194f, 0.0042f, 0.011f), 0.0012f, "TipRailT");
            Box(forgeStage, cabinetBrass, tipC + new Vector3(0f, -0.019f, 0.005f), new Vector3(0.194f, 0.0042f, 0.011f), 0.0012f, "TipRailB");
            // 底部星象炼金矮底座（深胡桃木 + 古铜厚箍 + 顶部皇家深靛蓝天鹅绒圆垫 + 暗金星环）
            var pedPos = new Vector3(0f, tipC.y - 0.035f, photoC.z + 0.010f);
            Box(forgeStage, cabinetBrass, new Vector3(0f, (tipC.y - 0.018f + pedPos.y) * 0.5f, photoC.z + 0.008f), new Vector3(0.018f, 0.022f, 0.012f), 0.002f, "PedStem");
            var fPed = MeshObj(forgeStage, ttMesh, cabinetWalnut, "ForgePed"); fPed.localPosition = pedPos; fPed.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var fRim = MeshObj(forgeStage, ttRimMesh, cabinetBrass, "ForgePedRim"); fRim.localPosition = pedPos; fRim.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var fVel = MeshObj(forgeStage, ttVelvetMesh, velvetMat, "ForgePedVelvet"); fVel.localPosition = pedPos; fVel.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var fEmb = MakeOverlayQuad(forgeStage, "ForgePedEmblem", slotRingMat, pedPos + new Vector3(0f, 0.0014f, 0f), new Vector2(0.118f, 0.092f), out _);
            fEmb.localRotation = Quaternion.Euler(90f, 0f, 0f);
            forgeStage.localScale = Vector3.zero;

            // —— 5. 兑换手办卡专属 · 星象全息召唤扫描仪（正圆古铜双轨星象仪框 + 圆形蓝绒窗心 + 8 向星钉）
            importStage = new GameObject("ImportStage").transform; importStage.SetParent(face, false);
            var scanC = ScanCenterPos;
            var astroRingMesh = Lathe(new[]
            {
                new Vector2(0.068f, -0.0055f), new Vector2(0.075f, -0.0055f), new Vector2(0.078f, -0.002f),
                new Vector2(0.078f, 0.002f), new Vector2(0.075f, 0.0055f), new Vector2(0.068f, 0.0055f),
                new Vector2(0.0655f, 0.002f), new Vector2(0.0655f, -0.002f), new Vector2(0.068f, -0.0055f)
            }, 56);
            var innerRingMesh = Lathe(new[]
            {
                new Vector2(0.0595f, -0.0032f), new Vector2(0.0635f, -0.0032f), new Vector2(0.0635f, 0.0032f),
                new Vector2(0.0595f, 0.0032f), new Vector2(0.0595f, -0.0032f)
            }, 56);
            // 圆形蓝绒扫描窗底板（完美内嵌于 innerRing 之内，消除方板露角穿模）
            var scanDiscMesh = Lathe(new[]
            {
                new Vector2(0f, -0.002f), new Vector2(0.0605f, -0.002f), new Vector2(0.0605f, 0.002f), new Vector2(0f, 0.002f)
            }, 48);
            importRingOuter = MeshObj(importStage, astroRingMesh, cabinetBrass, "AstroOuter");
            importRingOuter.localPosition = scanC + new Vector3(0f, 0f, 0.006f);
            importRingOuter.localRotation = Quaternion.Euler(90f, 0f, 0f);
            importRingInner = MeshObj(importStage, innerRingMesh, cabinetWalnut, "AstroInner");
            importRingInner.localPosition = scanC + new Vector3(0f, 0f, 0.008f);
            importRingInner.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var scanDisc = MeshObj(importStage, scanDiscMesh, velvetMat, "ScanVelvetDisc");
            scanDisc.localPosition = scanC + new Vector3(0f, 0f, 0.0085f);
            scanDisc.localRotation = Quaternion.Euler(90f, 0f, 0f);
            // 挂在星象外环上的 8 枚古铜星标刻度爪（随外环同步优雅平面自转）
            for (int k = 0; k < 8; k++)
            {
                float ang = k * 45f * Mathf.Deg2Rad;
                bool major = k % 2 == 0;
                float sz = major ? 0.0105f : 0.0068f;
                var node = BoxObj(importRingOuter, cabinetBrass, new Vector3(Mathf.Cos(ang) * 0.077f, 0f, Mathf.Sin(ang) * 0.077f), new Vector3(sz, 0.012f, sz), 0.002f, "AstroNode" + k);
                node.localRotation = Quaternion.Euler(0f, -k * 45f, 0f);
            }
            // 扫描仪下方古铜铭牌托台（精准托住 scanTip）+ 底部星象仪底座
            var sTipC = ScanTipPos;
            Box(importStage, cabinetBrass, new Vector3(scanC.x, (scanC.y - 0.074f + sTipC.y) * 0.5f, scanC.z + 0.008f), new Vector3(0.012f, 0.022f, 0.010f), 0.002f, "ScanNeck");
            Box(importStage, cabinetWalnut, sTipC + new Vector3(0f, 0f, 0.006f), new Vector3(0.205f, 0.036f, 0.009f), 0.0024f, "ScanTipBoard");
            Box(importStage, cabinetBrass, sTipC + new Vector3(0f, 0.019f, 0.005f), new Vector3(0.212f, 0.0042f, 0.011f), 0.0012f, "ScanTipRailT");
            Box(importStage, cabinetBrass, sTipC + new Vector3(0f, -0.019f, 0.005f), new Vector3(0.212f, 0.0042f, 0.011f), 0.0012f, "ScanTipRailB");
            var iPedPos = new Vector3(0f, sTipC.y - 0.035f, scanC.z + 0.010f);
            Box(importStage, cabinetBrass, new Vector3(0f, (sTipC.y - 0.018f + iPedPos.y) * 0.5f, scanC.z + 0.008f), new Vector3(0.018f, 0.022f, 0.012f), 0.002f, "ScanPedStem");
            var iPed = MeshObj(importStage, ttMesh, cabinetWalnut, "ImportPed"); iPed.localPosition = iPedPos; iPed.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var iRim = MeshObj(importStage, ttRimMesh, cabinetBrass, "ImportPedRim"); iRim.localPosition = iPedPos; iRim.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var iVel = MeshObj(importStage, ttVelvetMesh, velvetMat, "ImportPedVelvet"); iVel.localPosition = iPedPos; iVel.localScale = new Vector3(1.12f, 0.65f, 0.88f);
            var iEmb = MakeOverlayQuad(importStage, "ImportPedEmblem", slotRingMat, iPedPos + new Vector3(0f, 0.0014f, 0f), new Vector2(0.118f, 0.092f), out _);
            iEmb.localRotation = Quaternion.Euler(90f, 0f, 0f);
            importStage.localScale = Vector3.zero;
        }

        /// <summary>给顶部与独立主按钮加上贴身古铜暗木小托牌（随按钮一起弹出/悬停/缩放，零干扰射线）。</summary>
        void BuildButtonBrackets()
        {
            bBackFrame = MakeButtonBacking(bBack.chip.root, "BackBacking");
            bForgeFrame = MakeButtonBacking(bForge.chip.root, "ForgeBacking");
            bImportFrame = MakeButtonBacking(bImport.chip.root, "ImportBacking");
            bScanFrame = MakeButtonBacking(bScan.chip.root, "ScanBacking");
            hdrFrame = MakeButtonBacking(hdr.root, "HdrBacking");
            SyncTopBrackets();
        }

        Transform MakeButtonBacking(Transform parent, string name)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false);
            t.localPosition = new Vector3(0f, 0f, 0.0045f);
            // 单位 1x1 倒角框，由 SyncTopBrackets 按当前语言贴图真实宽高缩放
            var b = MeshObj(t, ChamferBox(new Vector3(1f, 1f, 0.0045f), 0.04f), cabinetBrass, "BrassBorder");
            b.localPosition = new Vector3(0f, 0f, 0.0012f);
            var w = MeshObj(t, ChamferBox(new Vector3(0.94f, 0.86f, 0.0050f), 0.04f), cabinetWalnut, "WoodCore");
            w.localPosition = Vector3.zero;
            ApplySculptLayer(t);
            return t;
        }

        /// <summary>切换中英文时，按最新贴图宽高自适应按钮背后的古铜暗木托框尺寸，并微调顶栏间距防英文碰撞。</summary>
        void SyncTopBrackets()
        {
            FitBacking(bBackFrame, bBack?.chip, 0.012f, 0.008f);
            FitBacking(bForgeFrame, bForge?.chip, 0.012f, 0.008f);
            FitBacking(bImportFrame, bImport?.chip, 0.012f, 0.008f);
            FitBacking(bScanFrame, bScan?.chip, 0.012f, 0.008f);
            FitBacking(hdrFrame, hdr, 0.018f, 0.010f);

            // 按当前语言实际宽度自动对齐顶栏三键，两侧稳留立柱球冠呼吸间隙，绝不粘连碰柱
            if (hdr != null && bBack != null && bForge != null && bImport != null)
            {
                float topY = BoardH + 0.040f, zb = Depth - 0.017f;
                float hdrHalf = hdr.w * 0.5f + 0.014f;
                float backX = Mathf.Min(-0.286f, -(hdrHalf + bBack.chip.w * 0.5f + 0.030f));
                bBack.rest = new Vector3(backX, topY, zb);
                bBack.chip.root.localPosition = bBack.rest;

                float forgeX = Mathf.Max(0.184f, hdrHalf + bForge.chip.w * 0.5f + 0.020f);
                float importX = Mathf.Max(0.298f, forgeX + bForge.chip.w * 0.5f + bImport.chip.w * 0.5f + 0.018f);
                bForge.rest = new Vector3(forgeX, topY, zb);
                bForge.chip.root.localPosition = bForge.rest;
                bImport.rest = new Vector3(importX, topY, zb);
                bImport.chip.root.localPosition = bImport.rest;
                if (madeStamp != null) madeStamp.root.localPosition = new Vector3(forgeX, topY - 0.034f, zb - 0.004f);
            }
        }

        static void FitBacking(Transform frame, Chip c, float padW, float padH)
        {
            if (!frame || c == null || c.w <= 0.001f) return;
            frame.localScale = new Vector3(c.w + padW, c.h + padH, 1f);
        }

        /// <summary>确保所有 3D 实体网格共享 SculptLayer 影棚主光层（透明氛围片不改）。</summary>
        void ApplySculptLayer(Transform root)
        {
            if (!root) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterial && r.sharedMaterial.shader && r.sharedMaterial.shader.name == "WarTable/CoverUnlit") continue;
                r.renderingLayerMask |= SculptLayer;
            }
        }

        // ================================================================ 每帧氛围与舞台动画

        /// <summary>每帧更新展厅氛围罩、星象日轮旋转、子流程主柜退景与前景锻造/扫描舞台。</summary>
        void TickCabinet(float dt, float closeFade = 1f)
        {
            if (!dimmerR) return;
            float intro = openT >= 0f ? Smooth(Mathf.Clamp01((Time.time - openT) / 0.55f)) : 0f;
            float kOpen = intro * closeFade;

            // 1. 展厅压暗球罩（头显 MR 下更通透保留真实桌面，编辑器里呈深海影棚）
            float maxDim = mr && mr.Active ? 0.44f : 0.84f;
            CampaignArt.Tint(dimmerR, new Color(0.018f, 0.028f, 0.056f, maxDim * kOpen));

            // 2. 展柜背板星象日轮缓慢自转 + 呼吸光晕
            float pulse = 0.90f + 0.10f * Mathf.Sin(Time.time * 1.4f);
            if (backHaloT) backHaloT.localRotation = Quaternion.Euler(0f, 0f, -Time.time * 2.8f);
            if (backHaloR) CampaignArt.Tint(backHaloR, new Color(1.0f, 0.85f, 0.48f, 0.34f * kOpen * pulse));
            if (backGlowR) CampaignArt.Tint(backGlowR, new Color(1.0f, 0.74f, 0.36f, 0.22f * kOpen * pulse));

            // 3. 子流程舞台聚焦：主柜平滑退居幕后并升起柔纱 + 前景星象光环
            bool inStage = !closing && mode != Mode.Shelf;
            stageFocus = Mathf.MoveTowards(stageFocus, inStage ? 1f : 0f, dt * 3.2f);
            float sf = Smooth(stageFocus);

            shelfRoot.localPosition = new Vector3(0f, -0.032f * sf, 0.25f * sf);
            shelfRoot.localScale = Vector3.one * Mathf.Lerp(1f, 0.84f, sf);

            if (stageVeilR)
            {
                stageVeilR.enabled = sf > 0.005f;
                CampaignArt.Tint(stageVeilR, new Color(0.018f, 0.032f, 0.064f, 0.82f * sf * closeFade));
            }
            if (stageHaloT)
            {
                stageHaloT.gameObject.SetActive(sf > 0.005f);
                stageHaloT.localRotation = Quaternion.Euler(0f, 0f, Time.time * 5.2f);
                stageHaloT.localScale = new Vector3(0.39f, 0.39f, 1f) * Mathf.Lerp(0.75f, 1f, sf);
                Color hc = mode == Mode.Forge ? new Color(0.68f, 0.96f, 0.72f, 0.48f * sf * closeFade) : new Color(1.0f, 0.84f, 0.46f, 0.46f * sf * closeFade);
                CampaignArt.Tint(stageHaloR, hc);
            }
            if (stageGlowT)
            {
                stageGlowT.gameObject.SetActive(sf > 0.005f);
                stageGlowT.localScale = new Vector3(0.52f, 0.52f, 1f) * Mathf.Lerp(0.75f, 1f, sf);
                Color gc = mode == Mode.Forge ? new Color(ForgeMintGlow.r, ForgeMintGlow.g, ForgeMintGlow.b, 0.26f * sf * closeFade * pulse)
                    : new Color(1.0f, 0.76f, 0.36f, 0.26f * sf * closeFade * pulse);
                CampaignArt.Tint(stageGlowR, gc);
            }

            // 4. 上传图片专属·鎏金大师画架升落
            bool wantForge = !closing && mode == Mode.Forge && !busy;
            forgeStageK = Mathf.MoveTowards(forgeStageK, wantForge ? 1f : 0f, dt * 3.6f);
            if (forgeStage)
            {
                float fk = Smooth(forgeStageK);
                forgeStage.gameObject.SetActive(fk > 0.002f);
                forgeStage.localScale = Vector3.one * fk;
                forgeStage.localPosition = new Vector3(0f, -0.045f * (1f - fk), 0f);
            }

            // 5. 兑换手办卡专属·星象全息扫描仪升落与平面正圆自转（绕圆环局部法线 Y 轴旋转，永不翻斜穿模）
            bool wantImport = !closing && mode == Mode.Import && scanFrame && scanFrame.gameObject.activeSelf;
            importStageK = Mathf.MoveTowards(importStageK, wantImport ? 1f : 0f, dt * 3.6f);
            if (importStage)
            {
                float ik = Smooth(importStageK);
                importStage.gameObject.SetActive(ik > 0.002f);
                importStage.localScale = Vector3.one * ik;
                importStage.localPosition = new Vector3(0f, -0.045f * (1f - ik), 0f);
                var faceUp = Quaternion.Euler(90f, 0f, 0f);
                if (importRingOuter) importRingOuter.localRotation = faceUp * Quaternion.Euler(0f, Time.time * 10f, 0f);
                if (importRingInner) importRingInner.localRotation = faceUp * Quaternion.Euler(0f, -Time.time * 16f, 0f);
            }
        }

        // ================================================================ 辅助网格与程序贴图

        Transform BoxObj(Transform parent, Material mat, Vector3 center, Vector3 size, float chamfer, string name)
        {
            var t = MeshObj(parent, ChamferBox(size, chamfer), mat, name);
            t.localPosition = center;
            return t;
        }

        Transform MakeOverlayQuad(Transform parent, string name, Material mat, Vector3 pos, Vector2 size, out MeshRenderer mrOut)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false);
            t.localPosition = pos; t.localScale = new Vector3(size.x, size.y, 1f);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = unitQuad;
            mrOut = t.gameObject.AddComponent<MeshRenderer>();
            mrOut.sharedMaterial = mat;
            mrOut.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mrOut.receiveShadows = false;
            return t;
        }

        /// <summary>皇家天鹅绒细密织纹贴图（128²，带微斜绒毛方向感）。</summary>
        static Texture2D VelvetTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "cab_velvet", anisoLevel = 4 };
            var px = new Color32[N * N];
            var rng = new System.Random(1218);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float weave = 0.90f + 0.06f * Mathf.Sin((x + y) * 0.65f) * Mathf.Sin((x - y) * 0.45f) + 0.04f * (float)rng.NextDouble();
                    byte b = (byte)Mathf.Clamp(weave * 255f, 0f, 255f);
                    px[y * N + x] = new Color32(b, b, b, 255);
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>径向柔和光斑贴图（用于背光与舞台暖金/翡翠氛围光晕）。</summary>
        static Texture2D RadialGlowTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "cab_glow" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        /// <summary>子流程柔羽化焦外幕纱贴图（中心饱满柔暗、四周平滑羽化无硬框）。</summary>
        static Texture2D RadialVeilTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "cab_veil" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                    float r = Mathf.Sqrt(u * u * 0.85f + v * v * 1.05f);
                    float a = 1f - Smooth((r - 0.42f) / 0.56f);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        /// <summary>内嵌暖金槽灯柔光渐变条（上亮下淡，自然洗亮台阶绒面）。</summary>
        static Texture2D SoftBarGlowTexture()
        {
            const int W = 64, H = 64;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "cab_barglow" };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = Mathf.Abs((x + 0.5f) / W * 2f - 1f);
                    float v = (y + 0.5f) / H; // 1 = 顶边灯槽处，0 = 向下渐隐
                    float ax = 1f - Smooth((u - 0.82f) / 0.18f);
                    float ay = Mathf.Pow(v, 1.8f) * (1f - Smooth((v - 0.88f) / 0.12f));
                    px[y * W + x] = new Color32(255, 255, 255, (byte)(ax * ay * 255f));
                }
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }

        /// <summary>18 格展位顶面暗金星环微刻徽记（内外双细圆环 + 8 向微星芒）。</summary>
        static Texture2D SlotEmblemTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "cab_slot_emblem" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float ang = Mathf.Atan2(v, u);
                    float outer = Mathf.Clamp01(1f - Mathf.Abs(r - 0.84f) / 0.045f);
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(r - 0.64f) / 0.032f) * 0.65f;
                    float ticks = (r > 0.66f && r < 0.82f) ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 4f)), 18f) * 0.55f : 0f;
                    float star = r < 0.24f ? Mathf.Clamp01(1f - r / 0.24f) * (0.28f + 0.72f * Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 2f)), 10f)) * 0.55f : 0f;
                    float a = r > 0.95f ? 0f : Mathf.Clamp01(Mathf.Max(Mathf.Max(outer, inner), Mathf.Max(ticks, star)));
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>兜底星象日轮金丝贴图（若编辑器未绑定 fx_halo，运行时自动生成双环刻度日轮）。</summary>
        static Texture2D FallbackAstrolabeTexture()
        {
            const int N = 256;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "cab_astrolabe" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v), ang = Mathf.Atan2(v, u);
                    float r1 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.90f) / 0.018f);
                    float r2 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.78f) / 0.014f);
                    float r3 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.56f) / 0.012f) * 0.75f;
                    float ray = (r > 0.56f && r < 0.90f) ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 12f)), 24f) * 0.5f : 0f;
                    float a = r > 0.96f ? 0f : Mathf.Clamp01(Mathf.Max(Mathf.Max(r1, r2), Mathf.Max(r3, ray)));
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }
    }
}
