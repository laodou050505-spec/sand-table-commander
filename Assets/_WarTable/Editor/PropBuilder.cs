using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 布景件（P2）：导入成预制体并摆到沙盘上。坐标是 Unity 码（玩家看过去 +X 在左手边）。
    /// 大件只放在左右布景带和两军身后的边上，不进两军布阵的区域。
    /// 菜单 WarTable/4 摆放布景。
    /// </summary>
    public static class PropBuilder
    {
        public const string Root = "Props";

        /// <summary>每种布景件的高度（米，沙盘本地；整盘再乘 BoardScale）。</summary>
        public static readonly Dictionary<string, float> Heights = new()
        {
            ["Tree_Oak_A"] = 0.078f, ["Tree_Oak_B"] = 0.068f, ["Tree_Pine_A"] = 0.088f, ["Tree_Pine_B"] = 0.092f, ["Tree_Dead"] = 0.058f, ["Bush_A"] = 0.018f,
            ["Rock_A"] = 0.032f, ["Rock_B"] = 0.016f, ["G_Chapel"] = 0.088f, ["G_Cottage_A"] = 0.064f, ["G_ClockTower"] = 0.105f, ["F_Spire"] = 0.092f, ["F_Habitat"] = 0.034f, ["F_Relay"] = 0.07f, ["F_Crates"] = 0.02f, ["F_Hive"] = 0.062f, ["Cottage_B"] = 0.044f, ["Cottage_C"] = 0.046f, ["Chapel"] = 0.068f, ["Windmill"] = 0.088f,
            ["Bridge_Stone"] = 0.024f, ["Watchtower_Ruin"] = 0.095f, ["KnightStatue_Brazier"] = 0.072f, ["Tent_Kingdom_B"] = 0.046f,
            ["Kingdom_Gatehouse"] = 0.092f, ["Clan_Stronghold"] = 0.095f, ["Ruined_Arch"] = 0.056f, ["Cliff_Cluster"] = 0.058f,
            ["Tent_Clan_A"] = 0.04f, ["Tent_Clan_B"] = 0.062f, ["Wagon_Supply"] = 0.024f, ["Haystack"] = 0.02f, ["Well"] = 0.024f,
            ["Campfire"] = 0.012f, ["Market_Stall"] = 0.028f, ["Barrels_Crates"] = 0.013f, ["Weapon_Rack"] = 0.026f, ["Archery_Target"] = 0.022f,
            ["Sheep_Flock"] = 0.013f, ["Jetty_Boat"] = 0.014f, ["Woodpile"] = 0.015f, ["Standing_Stones"] = 0.03f, ["Palisade_Clan"] = 0.04f,
            ["Wall_Stone"] = 0.011f,
            // 11-12 用户：“注意别把场景做得太空” → 未来时代被藏掉的中古布景都有未来版顶上：
            // 程序建模（Tools/make_future_crystals.py）：月面水晶簇（冰蓝 / 紫）、能量信标；P2：太阳能板阵、货运车、储罐、能量围栏、灯塔、充能架、蜂群骨刺
            ["F_Crystal_A"] = 0.05f, ["F_Crystal_B"] = 0.02f, ["F_Crystal_A_V"] = 0.05f, ["F_Crystal_B_V"] = 0.02f, ["F_Beacon"] = 0.017f, ["F_Beacon_V"] = 0.017f,
            // 现代时代（11-13）
            ["M_Command"] = 0.05f, ["M_Barracks"] = 0.034f, ["M_Watchtower"] = 0.078f, ["M_Crates"] = 0.014f, ["M_Truck"] = 0.027f, ["M_Sandbags"] = 0.011f,
            ["M_Container"] = 0.05f, ["M_Barricade"] = 0.016f, ["M_Target"] = 0.02f, ["M_Generator"] = 0.022f,
            ["M_Tent_Sand"] = 0.03f, ["M_Tent_Blue"] = 0.03f, ["M_Pickup"] = 0.021f,   // 军帐（替骨帐 / 条纹圆帐）、赤砂皮卡（替兽骨图腾）
            // 深空风格（11-13，样图 C）
            ["S_Command"] = 0.05f, ["S_Hab"] = 0.032f, ["S_Tower"] = 0.085f, ["S_Pod"] = 0.04f, ["S_Hauler"] = 0.026f, ["S_Crates"] = 0.016f, ["S_Barrier"] = 0.012f, ["S_Lamp"] = 0.036f,
            ["S_Wreck"] = 0.058f, ["S_Ribs"] = 0.03f, ["S_Derrick"] = 0.085f, ["S_Shack"] = 0.032f, ["S_ScrapWall"] = 0.03f, ["S_OreCart"] = 0.02f, ["S_Spire"] = 0.055f,   // 舰体、肋骨、岩柱的占地比原件大，按量出来的占地缩过（原件脚下的平台放不下会悬空）
            ["F_Rock_A"] = 0.032f, ["F_Rock_B"] = 0.016f, ["F_Standing_Stones"] = 0.03f,   // 去苔藓的玄武岩（Tools/make_future_rocks.py）
            ["F_Solar"] = 0.016f, ["F_Rover"] = 0.019f, ["F_Tank"] = 0.03f, ["F_Barrier"] = 0.012f, ["F_Pylon"] = 0.042f, ["F_Rack"] = 0.022f, ["F_Spikes"] = 0.034f,
        };

        public struct Place
        {
            public string id; public float x, z, yaw, scale;
            /// <summary>摆放表里的原坐标（Compose 贴组挪位后 x/z 会变；各时代的改位表 ModernSpot / FutureSpot / SpaceAt 仍按原坐标查）。</summary>
            public float ox, oz;
            public Place(string id, float x, float z, float yaw, float scale = 1f) { this.id = id; this.x = x; this.z = z; this.yaw = yaw; this.scale = scale; ox = x; oz = z; }
        }

        /// <summary>
        /// 摆放表（码；yaw：度，0 = 模型正面朝 +Z 即朝玩家）。用户要求“组合摆放”：一组一组的小场景（房子旁边有柴堆和木桶、
        /// 树三两成丛脚下有灌木石头、营帐围着篝火），不要一件一件均匀撒开。布阵区（|x|≤40，|z|≤40）不放大件。
        /// 摆完跑 <see cref="ClipAudit"/> 查互相穿插。
        /// </summary>
        /// <summary>哥特时代换掉的布景（11-11 用户：不同时代的场地要有简单变化、有自己风格的建筑）：原件 → 哥特版（同一位置、同一朝向）。
        /// 橡树另按“隔一棵换一棵枯树”处理。哥特版的模型还没做好（预制体不存在）就不摆，原件照常显示。</summary>
        public static readonly Dictionary<string, string> Gothic = new()
        {
            ["Chapel"] = "G_Chapel", ["Cottage_B"] = "G_Cottage_A", ["Cottage_C"] = "G_Cottage_A", ["Windmill"] = "G_ClockTower",
        };

        /// <summary>
        /// 现代时代换掉的布景（11-13，样图 A：蓝盾特勤 对 赤砂佣兵）。现代和中古是同一片乡野——树、灌木、岩石、草垛、羊群、柴堆、石桥、小船、
        /// 篝火都留着，只把“中古的人造物”换成现代军事设施（每一类都有替换件，场景不变空，见 scene-not-empty 那条教训）：
        /// 教堂 → 指挥所，农舍 → 板房营房，风车 → 岗楼，木桶货箱 / 武器架 → 弹药箱油桶，马车 → 军用卡车，石墙 → 沙袋墙，
        /// 瞭望塔废墟 → 生锈集装箱，木栅栏 → 路障，箭靶 → 靶架，货摊 / 水井 → 发电机拖车。模型还没做好的（预制体不存在）自动不摆、原件照常显示。
        /// </summary>
        public static readonly Dictionary<string, string> Modern = new()
        {
            ["Chapel"] = "M_Command", ["Cottage_B"] = "M_Barracks", ["Cottage_C"] = "M_Barracks",
            ["Barrels_Crates"] = "M_Crates", ["Weapon_Rack"] = "M_Crates", ["Wagon_Supply"] = "M_Truck", ["Wall_Stone"] = "M_Sandbags",
            ["Palisade_Clan"] = "M_Barricade", ["Archery_Target"] = "M_Target", ["Market_Stall"] = "M_Generator", ["Well"] = "M_Generator",
            // 11-13 用户：“注意地面的样子和场景的布置”。第一版只是一对一原地替换，结果：长条板房照着农舍的朝向歪七扭八、压着柴堆；
            // 集装箱摞在岩丘顶上；沙袋墙里圈着羊；两军营地还是条纹圆帐、骨帐和兽骨图腾。改成按“军营”重新布置（改位见 ModernSpot）：
            // 岩丘顶 → 岗楼（制高点哨位），风车 → 集装箱（麦田边的物资点），羊圈（沙袋围着）里的羊 → 弹药箱（弹药堆放场），
            // 骨帐 / 条纹圆帐 / 帅帐 → 军帐，兽骨图腾 → 赤砂皮卡
            ["Watchtower_Ruin"] = "M_Watchtower", ["Windmill"] = "M_Container", ["Sheep_Flock"] = "M_Crates",
            ["Tent_Clan_A"] = "M_Tent_Sand", ["Tent_Clan_B"] = "M_Pickup", ["Tent_Kingdom_B"] = "M_Tent_Blue", ["proc:pavilion"] = "M_Tent_Blue",
        };
        /// <summary>现代版孪生件相对原件的缩放（ModernSpot 里写了的以那边为准）。</summary>
        static readonly Dictionary<string, float> ModernScale = new() { ["Weapon_Rack"] = 0.85f };
        /// <summary>现代模型自带的底板埋进地里多深（码，模型原始比例）。参考图都带了一块浅色垫板，摆在草地上像个白托盘（11-13 近拍查出）：
        /// 车辆和小件（卡车 / 集装箱 / 路障 / 靶架 / 发电机 / 弹药箱 / 沙袋）按量出来的厚度整块埋掉；
        /// 房子（指挥所 / 板房 / 岗楼）的底板是水泥地基，埋掉大半、只露一道边。数是 /tmp/sp2/m_slab.cs 那种“逐层量占地”量出来的，换了模型要重量。</summary>
        static readonly Dictionary<string, float> ModernSink = new()
        {
            ["M_Truck"] = 0.12f, ["M_Container"] = 0.11f, ["M_Barricade"] = 0.07f, ["M_Target"] = 0.06f, ["M_Generator"] = 0.09f, ["M_Crates"] = 0.04f, ["M_Sandbags"] = 0.06f,
            ["M_Barracks"] = 0.07f, ["M_Command"] = 0.1f, ["M_Watchtower"] = 0.08f,
        };
        /// <summary>模型自己的朝向补偿（度）：卡车在模型里是斜着 45° 停的（车头朝 −X+Z）；写摆放时 yaw 一律按“车头朝向”（0 = 朝 +Z、90 = 朝 +X），这里补上。</summary>
        static readonly Dictionary<string, float> ModernYawFix = new() { ["M_Truck"] = 45f };

        /// <summary>
        /// 现代时代孪生件的改位（键 = 原件名和它在摆放表里的坐标；值 = 现代版放哪、朝哪、多大；id 写 "=" 就是按 Modern 表换，写 "" 就是这一处什么都不放）。
        /// 布置思路（坐标是码，长条的东西 yaw 0 = 长边顺着 X、90 = 顺着 Z）：
        /// · 右边村子 → 前进营地：三栋板房长边都顺着 Z、平行排在两条岔路之间（一对一替换时朝向是 220° / 120° / 160°，乱且压柴堆）；
        ///   指挥所摆正、紧挨大路口；发电机拖车靠着房子、不站在路中间（原来水井的位置在路口正中）；卡车顺着大路停在路边（旧马车脚下那块小平台上，别挪远——别处地面不平）。
        /// · 我军营地：军帐排成一排、长边顺着盘边；第二个兵器架换成照明发电机（不然一排全是弹药箱）；卡车顺着盘边停。
        /// · 敌军营地：军帐略微歪着摆（佣兵营地不那么齐整）；两头的路障从帐篷背后挪到营地前沿两角（朝着战场才叫路障）。
        /// </summary>
        static readonly Dictionary<(string, float, float), Place> ModernSpot = new()
        {
            // 前进营地
            [("Chapel", -55.2f, -3.6f)] = new("=", -55.6f, -4.3f, 0f),
            [("Well", -52.2f, 2.0f)] = new("=", -56.5f, 0.4f, 0f),
            [("Market_Stall", -45.5f, 9f)] = new("=", -41.7f, 10.2f, 90f),
            [("Barrels_Crates", -42f, 11.6f)] = new("=", -41.7f, 13.6f, 0f),
            [("Cottage_B", -45.5f, 16f)] = new("=", -45.8f, 13.8f, 90f),
            [("Cottage_C", -56f, 12f)] = new("=", -56.8f, 11.0f, 90f),
            [("Woodpile", -57.5f, 6.5f)] = new("", 0f, 0f, 0f),                       // 让位给板房
            [("Cottage_B", -44.5f, -7.5f)] = new("=", -44.9f, -7.3f, 90f),
            [("Woodpile", -41.2f, -12.2f)] = new("M_Crates", -41.3f, -13.8f, 40f, 0.85f),   // 板房带地基后比农舍长，原来的柴堆挤不下 → 换成一小堆弹药箱、往南让一点
            [("Wagon_Supply", -43f, -1f)] = new("=", -42.9f, -0.8f, 270f),            // 车头朝营地里（−X）
            [("Wall_Stone", -52.6f, -19.75f)] = new("", 0f, 0f, 0f),                 // 山坡上这一段放不平（未来时代也没放）：留成弹药场的入口
            [("Sheep_Flock", -56.3f, -17f)] = new("=", -56.3f, -17f, 20f, 1.3f),
            [("Sheep_Flock", -55.8f, -23.5f)] = new("=", -55.8f, -23.5f, 100f, 1.2f),
            [("Watchtower_Ruin", -50f, -35f)] = new("=", -50f, -35f, 180f, 1.15f),
            [("Windmill", -56f, 31.5f)] = new("=", -56.2f, 31.5f, 0f),
            // 我军营地
            [("Tent_Kingdom_B", -12.5f, 45.8f)] = new("=", -12.2f, 45.8f, 0f, 1.2f),
            [("proc:pavilion", -19.5f, 45.6f)] = new("=", -19.3f, 45.6f, 0f),
            [("proc:pavilion", -27f, 45.2f)] = new("=", -27.5f, 45.5f, 0f),
            [("proc:pavilion", 11.5f, 46.6f)] = new("=", 11.5f, 46.6f, 0f),
            [("Weapon_Rack", 13.6f, 42.4f)] = new("M_Generator", 13.8f, 42.4f, 0f),
            [("Wagon_Supply", 21.5f, 43.8f)] = new("=", 22.4f, 44.3f, 90f),          // 车头朝 +X，顺着盘边
            // 敌军营地
            [("Tent_Clan_A", -9.5f, -45f)] = new("=", -10.6f, -45.2f, -6f),
            // 这一顶骨帐脚下是个小土包（x −30…−14 一带落差近 1 码），6 码长的军帐四角悬空 1 cm（巡检查出）→ 换成一摞生锈集装箱（样图 A 里赤砂这边就有），缩到土台放得下
            [("Tent_Clan_A", -21.5f, -44.3f)] = new("M_Container", -21.5f, -44.3f, 8f, 0.85f),
            [("Tent_Clan_A", 14f, -45f)] = new("=", 13.8f, -44.9f, 6f),
            [("Tent_Clan_A", 28f, -43.4f)] = new("=", 28f, -44.2f, -5f, 0.95f),
            [("Tent_Clan_B", 2f, -44.5f)] = new("=", 1.3f, -45.3f, 100f),
            [("Palisade_Clan", -31f, -47.6f)] = new("=", -32.5f, -41.4f, 12f),
            [("Palisade_Clan", 31f, -47.6f)] = new("=", 32.8f, -40.4f, -10f),
        };
        /// <summary>现代时代另外加的布景（只在现代出现）：岩丘哨位的沙袋、麦田物资点的弹药箱、石桥桥头的检查站（路障 + 沙袋，错开摆在路两边）。</summary>
        static readonly Place[] ModernExtra =
        {
            // （岩丘哨位原来还有两段沙袋：坡顶平台只有 7×6 码，现代哨塔占满了，沙袋只能压在坡上、一半悬空 1~2 cm，12-10 巡检查出 → 不放）
            new("M_Crates", -72.5f, 39.5f, 30f),
            new("M_Barricade", 58.2f, 12.2f, 5f), new("M_Sandbags", 58.2f, 3.0f, -8f),
        };

        /// <summary>
        /// 深空风格（下标 4，11-13 用户选样图 C：星枪团 对 余烬矿帮，小行星战场）换掉的布景。近侧和右侧是星枪团的前进基地（钢蓝 + 白搪瓷），
        /// 远侧是余烬矿帮的矿场（焦红 + 炭黑、琥珀灯）；远角岩丘上是一段坠毁的舰体。每一类被藏掉的中古布景都有替换件（场景不能空）。
        /// 岩石 / 立石阵沿用未来风格去苔藓的玄武岩版；地面碎石、地灯、无人机也和未来共用（EraOnly.alsoIn）。
        /// 远侧（z &lt; −15）换成矿帮的版本见 SpaceRedSide；模型还没做好的（预制体不存在）自动不摆。
        /// </summary>
        public static readonly Dictionary<string, string> Space = new()
        {
            ["Chapel"] = "S_Command", ["Cottage_B"] = "S_Hab", ["Cottage_C"] = "S_Hab", ["Windmill"] = "S_Tower", ["Watchtower_Ruin"] = "S_Wreck",
            ["Tent_Kingdom_B"] = "S_Pod", ["Kingdom_Gatehouse"] = "S_Command", ["Clan_Stronghold"] = "S_Derrick", ["proc:pavilion"] = "S_Pod", ["Tent_Clan_A"] = "S_Shack", ["Tent_Clan_B"] = "S_OreCart", ["Palisade_Clan"] = "S_ScrapWall",
            ["Wagon_Supply"] = "S_Hauler", ["Barrels_Crates"] = "S_Crates", ["Weapon_Rack"] = "S_Crates", ["Market_Stall"] = "S_Crates", ["Woodpile"] = "S_Crates", ["Wall_Stone"] = "S_Barrier",
            ["Tree_Oak_A"] = "S_Lamp", ["Tree_Oak_B"] = "S_Lamp", ["Well"] = "S_Lamp", ["Archery_Target"] = "S_Lamp", ["Campfire"] = "S_Lamp",
            ["Tree_Pine_A"] = "S_Spire", ["Tree_Pine_B"] = "S_Spire", ["Haystack"] = "S_Spire", ["Tree_Dead"] = "S_Ribs", ["Sheep_Flock"] = "S_OreCart", ["Bush_A"] = "F_Rock_B",
            ["Rock_A"] = "F_Rock_A", ["Rock_B"] = "F_Rock_B", ["Cliff_Cluster"] = "F_Rock_A", ["Standing_Stones"] = "F_Standing_Stones",
        };
        /// <summary>最远一排（z &lt; −38，矿帮的营地）：星枪团的灯柱 / 货箱在那边换成残骸肋骨 / 矿车 / 岩柱。</summary>
        static readonly Dictionary<string, string> SpaceRedSide = new() { ["S_Lamp"] = "S_Ribs", ["S_Crates"] = "S_OreCart" };
        /// <summary>个别位置另外指定（键 = 原件名和摆放表坐标）：矿帮营地的篝火 → 一小车发光的余烬矿（顶替火堆）；立石圈那个小丘上立钻井架；"" = 这一处不放。</summary>
        static readonly Dictionary<(string, float, float), string> SpaceAt = new()
        {
            [("Campfire", -15.5f, -43f)] = "S_OreCart", [("Campfire", 19.5f, -42.5f)] = "S_OreCart",
            // 钻井架立在矿帮营地正中（顶替兽骨图腾）：那里地面平。立石圈的小丘上放不平（四条腿悬空 2 cm，巡检查出）
            [("Tent_Clan_B", 2f, -44.5f)] = "S_Derrick", [("Woodpile", 18.4f, -45.4f)] = "",
            [("Tent_Clan_A", -21.5f, -44.3f)] = "S_Spire",   // 这一处脚下是个土包（现代风格也是因为放不平换了件）：棚屋会斜着半埋 → 一簇岩柱
            [("Wall_Stone", -52.6f, -19.75f)] = "",     // 山坡上这一段放不平（未来 / 现代也没放）
        };
        /// <summary>深空风格里沿用 ModernSpot 位置 / 朝向的原件。</summary>
        static readonly HashSet<string> SpaceSpotFrom = new() { "Chapel", "Cottage_B", "Cottage_C", "Well", "Market_Stall", "Barrels_Crates" };
        /// <summary>深空版孪生件相对原件的缩放（按原件名）；SpaceIdScale 按深空件名（不管顶替的是谁）。</summary>
        // 废哨塔 → 坠毁舰体：岩丘坡顶平台只有 7×6 码，原尺寸的舰体 9×12 码，两头悬在坡外 7~9 cm（12-09 起巡检一直报）→ 缩到坡顶放得下
        static readonly Dictionary<string, float> SpaceScale = new() { ["Watchtower_Ruin"] = 0.6f, ["Haystack"] = 0.5f, ["Campfire"] = 0.55f, ["Well"] = 0.8f, ["Archery_Target"] = 0.7f, ["Woodpile"] = 0.8f, ["Sheep_Flock"] = 0.9f, ["Bush_A"] = 1.4f };

        /// <summary>未来时代换掉的布景（11-12，样图 A：白色陶瓷 + 天青光）：教堂 → 指挥塔，农舍 → 居住舱，风车 → 通讯站。</summary>
        /// <summary>
        /// 未来时代孪生件的改位（键 = 原件名和它在摆放表里的坐标）：氏族营地后沿的四段木栅栏贴着木框、夹在帐篷后面，
        /// 蜂巢塔是胖柱子，原位会探出木框 / 压到帐篷底座（穿模巡检查出）→ 外侧两段挪到营地两角，内侧两段不放。null = 这一处不放。
        /// </summary>
        static readonly Dictionary<(string, float, float), (float x, float z)?> FutureSpot = new()
        {
            [("Palisade_Clan", -31f, -47.6f)] = (-33f, -46.8f), [("Palisade_Clan", 31f, -47.6f)] = (33f, -46.8f),
            [("Palisade_Clan", -23.5f, -48.6f)] = null, [("Palisade_Clan", 23.5f, -48f)] = null,
            // 羊圈石墙在山坡上的那一段：地面落差近 1 cm，笔直的能量围栏光板放不平（一半悬空，巡检查出）→ 不放，留成围栏的缺口
            [("Wall_Stone", -52.6f, -19.75f)] = null,
        };

        public static readonly Dictionary<string, string> Future = new()
        {
            ["Chapel"] = "F_Spire", ["Cottage_B"] = "F_Habitat", ["Cottage_C"] = "F_Habitat", ["Windmill"] = "F_Relay",
            // 11-12 用户：未来时代的场景要相应地改 → 木桶货箱 → 货运集装箱；敌军的木栅栏、瞭望塔废墟 → 黑色六边形蜂巢塔（样图 A）
            ["Barrels_Crates"] = "F_Crates", ["Palisade_Clan"] = "F_Hive", ["Watchtower_Ruin"] = "F_Hive",
            // 11-12 用户：“注意别把场景做得太空” → 原来只是藏起来的那 53 件也各有未来版（没做出来的预制体自动跳过，仍旧只是藏）
            ["Tree_Pine_A"] = "F_Crystal_A", ["Tree_Pine_B"] = "F_Crystal_A", ["Tree_Oak_A"] = "F_Pylon", ["Tree_Oak_B"] = "F_Pylon", ["Tree_Dead"] = "F_Spikes", ["Bush_A"] = "F_Crystal_B",
            ["Haystack"] = "F_Tank", ["Sheep_Flock"] = "F_Solar", ["Wall_Stone"] = "F_Barrier", ["Woodpile"] = "F_Crates", ["Wagon_Supply"] = "F_Rover", ["Market_Stall"] = "F_Tank",
            ["Well"] = "F_Pylon", ["Archery_Target"] = "F_Rack", ["Weapon_Rack"] = "F_Rack", ["Campfire"] = "F_Beacon",
            // 岩石和立石阵留着，但中古贴图上有绿苔藓，月面上不协调 → 换成去苔藓的玄武岩版（同一个模型）
            ["Rock_A"] = "F_Rock_A", ["Rock_B"] = "F_Rock_B", ["Standing_Stones"] = "F_Standing_Stones",
        };
        /// <summary>虚空蜂群那半边场地（z &lt; −15）换成蜂群的版本：紫水晶、紫光信标；光棱的白货箱 / 灯塔在那边换成骨刺 / 紫水晶。</summary>
        static readonly Dictionary<string, string> FutureSwarmSide = new()
        {
            ["F_Crystal_A"] = "F_Crystal_A_V", ["F_Crystal_B"] = "F_Crystal_B_V", ["F_Beacon"] = "F_Beacon_V", ["F_Crates"] = "F_Spikes", ["F_Pylon"] = "F_Crystal_A_V", ["F_Tank"] = "F_Spikes",
        };
        /// <summary>未来版孪生件相对原件的缩放（原件比较小的：柴堆 → 货箱）。</summary>
        static readonly Dictionary<string, float> FutureScale = new() { ["Woodpile"] = 0.7f, ["Sheep_Flock"] = 1.15f };
        /// <summary>未来时代藏起来的布景（名字前缀）：月面基地上没有树、灌木、草垛、羊群、柴堆、马车、货摊、水井、箭靶、武器架、篝火、小船、石墙。
        /// 岩石、立石阵、石桥留着。散布的草丛（Scatter）、篝火的烟和火、飞鸟（Ambient）也一起藏，见 Build 末尾。</summary>
        public static readonly string[] FutureHidden = { "Tree_", "Bush_", "Haystack", "Sheep_", "Woodpile", "Wagon_", "Market_", "Well", "Archery_", "Weapon_Rack", "Campfire", "Jetty_", "Wall_Stone", "KnightStatue_", "Ruined_Arch", "Kingdom_Gatehouse", "Clan_Stronghold" };

        /// <summary>
        /// 12-09 领导反馈“边缘装饰太乱、到处都是，要有大中小、松紧之分”，12-10 用户在实机截图上圈了一处示范：
        /// 蓝圈 = 一件大件压在中间；绿圈 = 中件紧贴着围一圈；黄点 = 小件散在更外一圈、间距比中件大；白点 = 最细的碎石朝战场方向拖出去当引导。
        /// 所以整条外沿只留 Vigs 里写好的 6 处小景（西侧 3 处、东侧 3 处，彼此隔出大片空地），每处按配方摆：
        ///   ① 主件（大，放大 BigScale）：一眼认得出的地标，正面朝战场并略偏向玩家座位；
        ///   ② 衬景高件（大）：贴在主件背后（朝岛外那一侧）当背景，不挡主件；
        ///   ③ 中件：贴着主件围一圈，彼此间隙很小；
        ///   ④ 小件（缩小 SmallScale）：再外一圈，间距比中件大；
        ///   ⑤ 引导尾：三四块越来越小的碎石，朝最近一路兵线（±40, 0）一块块拖出去，越远越稀。
        /// 配方里的件优先用摆放表里同名、离主件最近的那件（各时代改位表按原坐标查，这样键不丢），表里不够就新加一件。
        /// 配方以外的可动件全部去掉；帅旗、程序圆帐、石桥、栈桥、石墙羊圈、木栅、武器架、箭靶这些功能件不动。
        /// 各件逐个做占地避让（河、石板路、麦田、对战区、主堡 / 箭楼台基、已摆的件），挤不下就放弃这一件。
        /// </summary>
        public static Place[] Layout => ComposeEnabled ? (composed ??= Compose(LayoutRaw)) : LayoutRaw;
        /// <summary>每处小景：主件 (x, z) + 引导方向 (dx, dz)。Compose 填。</summary>
        public static readonly List<Vector4> Vignettes = new();
        static Place[] composed;
        /// <summary>关掉构图跑巡检 = 改动前的基线（对比有多少穿模是构图造成的）。</summary>
        public static bool ComposeEnabled = true;
        public const float BigScale = 1.30f, SmallScale = 0.80f;
        /// <summary>避让余量 / 主件到中件圈的间隙 / 中件圈到小件圈的间隙（码）。</summary>
        public const float ClearGap = 0.25f, MedGap = 0.7f, SmlGap = 1.8f;

        /// <summary>一处小景的配方。条目写 "id" 或 "id*缩放"，用 / 分隔；mx / mz 不是 NaN 时主件挪到那里（只挪没有改位表的件）。</summary>
        sealed class Vig
        {
            public readonly string name, anchor; public readonly float ax, az, mx, mz;
            public readonly (string id, float s)[] back, med, sml, trail;
            public Vig(string name, string anchor, float ax, float az, float mx, float mz, string back, string med, string sml, string trail)
            {
                this.name = name; this.anchor = anchor; this.ax = ax; this.az = az; this.mx = mx; this.mz = mz;
                this.back = Parse(back); this.med = Parse(med); this.sml = Parse(sml); this.trail = Parse(trail);
            }
            static (string, float)[] Parse(string s)
            {
                if (string.IsNullOrEmpty(s)) return System.Array.Empty<(string, float)>();
                var parts = s.Split('/'); var r = new (string, float)[parts.Length];
                for (int k = 0; k < parts.Length; k++)
                {
                    int star = parts[k].IndexOf('*');
                    r[k] = star < 0 ? (parts[k], 1f) : (parts[k].Substring(0, star), float.Parse(parts[k].Substring(star + 1), System.Globalization.CultureInfo.InvariantCulture));
                }
                return r;
            }
        }
        const float Stay = float.NaN;
        /// <summary>6 处小景配方（12-10）。每处一个主题：大件说明“这是哪儿”，中件说明“这里的人在干什么”，小件和碎石把视线引回战场。</summary>
        static readonly Vig[] Vigs =
        {
            // 西侧（玩家右手）近角：风车磨坊——麦田边的风车，脚下堆着草垛、粮车、水井
            new("风车磨坊", "Windmill", -71f, 45f, Stay, Stay,
                back: "Tree_Oak_B", med: "Haystack/Haystack/Wagon_Supply/Well", sml: "Woodpile/Barrels_Crates/Bush_A", trail: "Rock_B*0.62/Rock_B*0.5/Rock_B*0.4"),
            // 西侧中段：村口教堂——教堂领头，农舍、货摊、马车贴着围成村口
            new("村口教堂", "Chapel", -75.5f, -5f, Stay, Stay,
                back: "Tree_Oak_A", med: "Cottage_B/Cottage_C/Market_Stall/Wagon_Supply", sml: "Barrels_Crates/Woodpile/Bush_A", trail: "Rock_B*0.62/Rock_B*0.5/Rock_B*0.4"),
            // 西侧远角：崖岗废哨——岩丘顶上的废哨塔，脚下乱石
            new("崖岗废哨", "Watchtower_Ruin", -68.5f, -48.5f, Stay, Stay,
                back: "Tree_Pine_B", med: "Cliff_Cluster*0.72/Rock_A/Rock_A", sml: "Rock_B/Bush_A/Bush_A", trail: "Rock_B*0.62/Rock_B*0.5/Rock_B*0.4"),
            // 东侧（玩家左手）近角，就是 12-10 用户圈的那一处：河岸伐木营——一棵老橡树压阵，柴垛、木车、大石贴着围，木桶草垛散在外圈
            new("河岸伐木营", "Tree_Oak_A", 45.5f, 46f, 51f, 55f,
                back: "", med: "Woodpile*1.45/Woodpile*1.3/Wagon_Supply/Rock_A", sml: "Barrels_Crates/Haystack*0.85/Bush_A", trail: "Rock_B*0.62/Rock_B*0.5/Rock_B*0.4/Rock_B*0.32"),
            // 东侧中段：圣殿骑士遗迹——高大骑士火盆雕像独自压阵（大），矮化断拱与宽苔灌木紧贴形成不等边三角（中），外圈小灌木与递减碎石轻巧收尾并留出大片河岸草地（小）
            new("圣殿骑士遗迹", "KnightStatue_Brazier", 54.8f, -12.5f, Stay, Stay,
                back: "", med: "Ruined_Arch*0.72/Bush_A*1.65", sml: "Bush_A*0.85/Rock_B*0.90", trail: "Rock_B*0.62/Rock_B*0.42/Rock_B*0.28"),
            // 东侧远角（河对岸瀑布山脚）：瀑布崖林——崖石领头，松林在背后
            new("瀑布崖林", "Cliff_Cluster", 74.2f, -51.5f, Stay, Stay,
                back: "Tree_Pine_A/Tree_Pine_B", med: "Rock_A/Rock_A/Bush_A*1.3", sml: "Bush_A/Rock_B/Rock_B", trail: "Rock_B*0.55/Rock_B*0.42"),
        };
        enum Tier { Fixed, Large, Medium, Small }
        static Tier TierOf(string id)
        {
            if (id.StartsWith("std:") || id.StartsWith("proc:") || id.StartsWith("demo:")) return Tier.Fixed;
            switch (id)
            {
                case "Bridge_Stone": case "Jetty_Boat": case "Wall_Stone": case "Sheep_Flock": case "Palisade_Clan":
                case "Weapon_Rack": case "Archery_Target": return Tier.Fixed;
                case "Campfire": return Tier.Medium;   // 有火有烟，是营地的视觉中心
            }
            float h = Heights.TryGetValue(id, out var hh) ? hh : 0.03f;
            return h >= 0.05f ? Tier.Large : h >= 0.02f ? Tier.Medium : Tier.Small;
        }

        /// <summary>替换件这一处能不能落脚：不压麦田 / 河 / 路、不出岛沿（用件宽 r）。</summary>
        static bool BadTw(float x, float z, float r)
        {
            if (Mathf.Abs(x) > BoardMap.HalfX - 0.4f - r || Mathf.Abs(z) > BoardMap.HalfZ - 0.4f - r) return true;
            for (int k = 0; k < 8; k++)
            {
                float ang = k * 45f * Mathf.Deg2Rad;
                if (ScatterBuilder.InField(x + Mathf.Cos(ang) * r, z + Mathf.Sin(ang) * r)) return true;
            }
            if (BoardMap.RiverDistance(x, z) < BoardMap.RiverHalfWidth + r) return true;
            return BoardMap.RoadDistance(x, z) < BoardMap.RoadHalfWidth * 0.7f + r * 0.8f;
        }

        /// <summary>脚印一圈的地面落差（码）：替换件是整块平底，坡上落差大了会一半悬空。</summary>
        static float FlatGap(float x, float z, float r, System.Func<float, float, float> ground = null)
        {
            ground ??= BoardMap.Height;
            float lo = ground(x, z), hi = lo;
            for (int k = 0; k < 12; k++)
            {
                float ang = k * Mathf.PI * 2f / 12f;
                float h = ground(x + Mathf.Cos(ang) * r, z + Mathf.Sin(ang) * r);
                lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
            }
            return hi - lo;
        }

        /// <summary>这一点朝场内（战场中心）的方向。沙盘边缘的件据此一致朝内，形成引导。</summary>
        static Vector2 Inward(float x, float z)
        {
            var v = new Vector2(-x, -z);
            return v.sqrMagnitude < 1e-4f ? new Vector2(0f, -1f) : v.normalized;
        }

        /// <summary>摆放表里的位置本身就是「势」的来源，所以用坐标做确定性抖动（不用随机数，每次重建结果一样）。</summary>
        static float Jitter(float x, float z, float amp)
        {
            float h = Mathf.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f;
            return (h - Mathf.Floor(h) - 0.5f) * 2f * amp;
        }

        static Place[] Compose(Place[] src)
        {
            footCache.Clear();
            int n = src.Length;
            // 河道、石板大道不能压（巡检会报压河 / 压路）
            bool ClearOfRiverRoad(string id, float x, float z, float r)
            {
                if (BoardMap.RiverDistance(x, z) < BoardMap.RiverHalfWidth * 1.35f + r) return false;
                foreach (var mt in MayTouchRoad) if (id.Contains(mt)) return true;
                return BoardMap.RoadDistance(x, z) >= BoardMap.RoadHalfWidth + r + 0.3f;
            }
            // ── 1. 功能件就位；其余可动件进“备选池”，按配方取用
            var o = new List<Place>(src);
            var tiers = new List<Tier>(n);
            for (int i = 0; i < n; i++) tiers.Add(TierOf(src[i].id));
            float RawR(string id)
            {
                float r = FootRadius(id);
                foreach (var tbl in new[] { Gothic, Modern, Future, Space })
                    if (tbl.TryGetValue(id, out var tid) && !string.IsNullOrEmpty(tid) && tid != "=") r = Mathf.Max(r, FootRadius(tid));
                return r;
            }
            float R(int i) => RawR(o[i].id) * o[i].scale;
            var placed = new List<int>();
            var extraSpots = new List<(float x, float z, float r)>();
            foreach (var e in ModernExtra) extraSpots.Add((e.x, e.z, FootRadius(e.id) * e.scale));
            var used = new bool[n];
            for (int i = 0; i < n; i++) if (tiers[i] == Tier.Fixed) { placed.Add(i); used[i] = true; }
            // 取一件：池里同名、离 (x, z) 最近的那件；没有就新加一件（新件的原坐标 = 主件处，不会撞上各时代改位表的键）
            int Take(string id, float x, float z, float baseScale)
            {
                int best = -1; float bd = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (used[i] || o[i].id != id) continue;
                    float d = new Vector2(o[i].x - x, o[i].z - z).sqrMagnitude;
                    if (d < bd) { bd = d; best = i; }
                }
                if (best >= 0) { used[best] = true; var q = o[best]; q.scale = src[best].scale * baseScale; o[best] = q; return best; }
                o.Add(new Place(id, x, z, 0f, 0.9f * baseScale)); tiers.Add(TierOf(id));
                return o.Count - 1;
            }
            // 能不能放在这一点：不压河 / 路 / 麦田、不出岛沿、不进对战区和台基、不和已摆的件挤在一起
            bool Free(int i, float px, float pz)
            {
                float ri = R(i);
                if (!ClearOfRiverRoad(o[i].id, px, pz, ri)) return false;
                if (Mathf.Abs(px) > BoardMap.HalfX - 0.4f - ri || Mathf.Abs(pz) > BoardMap.HalfZ - 0.4f - ri) return false;   // 整个脚印都在岛沿内（巡检按 0.15 码判出框）
                // 麦田：中心 + 脚印一圈 8 点都不能落进去（只查中心时大树 / 水井的边会压到麦子上）
                if (ScatterBuilder.InField(px, pz)) return false;
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * 45f * Mathf.Deg2Rad;
                    if (ScatterBuilder.InField(px + Mathf.Cos(ang) * ri, pz + Mathf.Sin(ang) * ri)) return false;
                }
                if (Mathf.Abs(px) < 46f && Mathf.Abs(pz) < 44f) return false;          // 对战区（双路 + 野区）
                if (BoardMap.MobaFlatBlend(px, pz, out _) > 0.2f) return false;        // 主堡高台 / 箭楼台基
                foreach (int j in placed)
                {
                    float need = R(j) + R(i) + ClearGap;
                    if (new Vector2(o[j].x - px, o[j].z - pz).sqrMagnitude < need * need) return false;
                }
                foreach (var (ex, ez, er) in extraSpots)
                {
                    float need = er + R(i) + ClearGap;
                    if (new Vector2(ex - px, ez - pz).sqrMagnitude < need * need) return false;
                }
                return true;
            }
            int pulled = 0, dropped = 0;
            Vignettes.Clear();
            var report = new List<string>();
            foreach (var v in Vigs)
            {
                // ── 2. 主件：留在手摆的位置（或配方指定处），放大，正面朝战场并略偏向玩家座位
                int a = -1;
                for (int i = 0; i < n; i++)
                    if (!used[i] && o[i].id == v.anchor && new Vector2(o[i].x - v.ax, o[i].z - v.az).magnitude < 4f) { a = i; used[i] = true; break; }
                if (a < 0) { o.Add(new Place(v.anchor, v.ax, v.az, 0f)); tiers.Add(TierOf(v.anchor)); a = o.Count - 1; }
                float raw = o[a].scale;
                // 主件落座：先按放大后的尺寸在手摆位置（或配方指定处）6 码内找一处 Free 的位置（不压河路麦田、不出岛沿）；
                // 放不下就缩回原尺寸再找；还不行就原样留在手摆位置（原摆放表是巡检过的）
                float bx = float.IsNaN(v.mx) ? v.ax : v.mx, bz = float.IsNaN(v.mx) ? v.az : v.mz;
                bool Seat(float sc)
                {
                    var q0 = o[a]; q0.scale = sc; o[a] = q0;
                    float fr = R(a) * 1.25f, gap0 = FlatGap(bx, bz, fr);   // 挪位不许比手摆处更斜（风车、废哨要站在平顶上）
                    for (int ring = 0; ring <= 12; ring++)
                        for (int k = 0; k < (ring == 0 ? 1 : 12); k++)
                        {
                            float ang = (k * 30f + ring * 15f) * Mathf.Deg2Rad, px = bx + Mathf.Cos(ang) * ring * 0.5f, pz = bz + Mathf.Sin(ang) * ring * 0.5f;
                            if (!Free(a, px, pz)) continue;
                            if (ring > 0 && FlatGap(px, pz, fr) > gap0 + 0.25f) continue;
                            var q = o[a]; q.x = px; q.z = pz; o[a] = q;
                            return true;
                        }
                    return false;
                }
                if (!Seat(raw * BigScale) && !Seat(raw)) { var q = o[a]; q.scale = raw; q.x = v.ax; q.z = v.az; o[a] = q; }
                // 引导方向：朝最近一路兵线（东路 / 西路的中点 ±40, 0）
                var dir = new Vector2(Mathf.Sign(o[a].x) * 40f - o[a].x, -o[a].z);
                dir = dir.sqrMagnitude < 1e-4f ? Inward(o[a].x, o[a].z) : dir.normalized;
                {
                    var face = (dir + new Vector2(0f, 0.9f)).normalized;
                    var q = o[a]; q.yaw = Mathf.Atan2(face.x, face.y) * Mathf.Rad2Deg + Jitter(q.x, q.z, 8f); o[a] = q;
                }
                placed.Add(a);
                Vignettes.Add(new Vector4(o[a].x, o[a].z, dir.x, dir.y));
                float ax = o[a].x, az = o[a].z, ra = R(a);
                var got = new List<string>();
                // 绕主件找位置：先按理想角度 / 半径试；挤不下就把角度左右推开、半径一层层放大
                bool Ring(int i, float radius, float deg, float grow, float yawJitter)
                {
                    for (int step = 0; step < 24; step++)
                    {
                        float d2 = deg + (step % 2 == 0 ? 1f : -1f) * (step / 2) * 9f;
                        var d = Rotate(dir, d2);
                        float want = radius + (step / 6) * grow;
                        float px = ax + d.x * want, pz = az + d.y * want;
                        if (!Free(i, px, pz)) continue;
                        var q = o[i]; q.x = px; q.z = pz; q.yaw = o[a].yaw + Jitter(px, pz, yawJitter); o[i] = q;
                        placed.Add(i); pulled++; got.Add(o[i].id);
                        return true;
                    }
                    dropped++;
                    return false;
                }
                // ── 3. 衬景高件：贴在主件背后（朝岛外那一侧，偏左偏右各一棵），当背景
                for (int k = 0; k < v.back.Length; k++)
                {
                    int i = Take(v.back[k].id, ax, az, BigScale * v.back[k].s);
                    float side = v.back.Length == 1 ? 0f : (k % 2 == 0 ? -1f : 1f);
                    Ring(i, ra + MedGap + R(i), 180f + side * 42f, 0.9f, 12f);
                }
                // ── 4. 中件：紧贴主件围一圈，间隙很小
                float maxMed = 0f;
                for (int k = 0; k < v.med.Length; k++)
                {
                    int i = Take(v.med[k].id, ax, az, v.med[k].s);
                    float t = (k + 0.5f) / v.med.Length;
                    if (Ring(i, ra + MedGap + R(i), -110f + t * 220f + Jitter(ax + k, az, 10f), 0.8f, 15f)) maxMed = Mathf.Max(maxMed, R(i));
                }
                // ── 5. 小件：再外一圈，间距比中件大
                float smlR = ra + MedGap + 2f * maxMed + SmlGap;
                for (int k = 0; k < v.sml.Length; k++)
                {
                    int i = Take(v.sml[k].id, ax, az, SmallScale * v.sml[k].s);
                    float t = (k + 0.5f) / v.sml.Length;
                    Ring(i, smlR + R(i), -95f + t * 190f + Jitter(ax, az + k, 14f), 1.4f, 25f);
                }
                // ── 6. 引导尾：越来越小的碎石朝兵线一块块拖出去，左右轻轻错开
                for (int k = 0; k < v.trail.Length; k++)
                {
                    int i = Take(v.trail[k].id, ax, az, SmallScale * v.trail[k].s);
                    float dist = smlR + 2.6f + k * 2.7f;
                    bool ok = false;
                    for (int step = 0; step < 16 && !ok; step++)
                    {
                        float branch = (k % 2 == 0 ? 7f : -7f) + (step % 2 == 0 ? 1f : -1f) * (step / 2) * 11f;
                        var d = Rotate(dir, branch);
                        float px = ax + d.x * dist, pz = az + d.y * dist;
                        if (!Free(i, px, pz)) continue;
                        var q = o[i]; q.x = px; q.z = pz; q.yaw = Jitter(px, pz, 180f); o[i] = q; ok = true;
                    }
                    if (!ok) { dropped++; continue; }
                    placed.Add(i); pulled++; got.Add(o[i].id);
                }
                report.Add($"{v.name}（{o[a].id}@{ax:0},{az:0}）：{string.Join("/", got)}");
            }

            // ── 7. 战场外翼、河岸空档与阵营侧翼增补写实自然林木与低矮灌木簇（严格避开双路兵线、开阔中场 |x|<42 & |z|<42、河道/道路与穿模）
            bool FreeGrove(int i, float px, float pz)
            {
                if (!Free(i, px, pz)) return false;
                float ri = R(i);
                // 确保整块中央主战场绝对开阔通透，只允许在左右自然缓冲坡地 |x|>=43 或南北两军翼缘 |z|>=47 生长
                if (Mathf.Abs(px) < 42.5f && Mathf.Abs(pz) < 42.5f) return false;
                foreach (var mw in BoardMap.MobaWalls)
                    if (Mathf.Abs(px - mw.Cx) <= mw.HalfW + ri + 1.8f && Mathf.Abs(pz - mw.Cz) <= mw.HalfD + ri + 1.8f) return false;
                foreach (var mt in BoardMap.MobaTowers)
                    if (new Vector2(px - mt.Cx, pz - mt.Cz).magnitude < mt.Radius + ri + 4.0f) return false;
                foreach (var mb in BoardMap.MobaBushes)
                    if (new Vector2(px - mb.x, pz - mb.y).magnitude < BoardMap.MobaBushRadius + ri + 1.6f) return false;
                // 树与已有物件间拉开安全冠幅间隙，确保零穿插；平地度限制防止树干半悬空在陡崖边
                foreach (int j in placed)
                {
                    float minGap = (o[i].id.StartsWith("Tree_") && o[j].id.StartsWith("Tree_")) ? 2.6f : (R(j) + ri + 1.0f);
                    if (new Vector2(o[j].x - px, o[j].z - pz).magnitude < Mathf.Max(R(j) + ri + 0.9f, minGap)) return false;
                }
                if (FlatGap(px, pz, Mathf.Max(0.8f, ri)) >= 2.2f) return false;
                return true;
            }
            var naturalGroves = new (float gx, float gz, (string id, float dx, float dz, float sc)[] items)[]
            {
                // 左岸溪谷南北自然林带空档
                ( 52.5f,  22.0f, new[] { ("Tree_Oak_A", 0f, 0f, 1.06f), ("Tree_Pine_A", 2.8f, -2.5f, 0.88f), ("Bush_A", -1.9f, 1.8f, 1.05f) }),
                ( 53.0f, -34.0f, new[] { ("Tree_Pine_A", 0f, 0f, 1.08f), ("Tree_Oak_B", -2.6f, 2.2f, 0.84f), ("Bush_A", 2.0f, 2.1f, 0.95f) }),
                ( 73.0f,  14.0f, new[] { ("Tree_Pine_A", 0f, 0f, 1.12f), ("Tree_Pine_B", 1.8f, -3.4f, 0.82f), ("Bush_A", -2.2f, -1.5f, 1.0f) }),
                ( 73.5f, -24.0f, new[] { ("Tree_Pine_B", 0f, 0f, 1.05f), ("Bush_A", -2.1f, 2.0f, 1.10f), ("Bush_A", 1.5f, 2.6f, 0.86f) }),
                // 右岸坡地与两翼自然缓冲林缘
                (-52.5f,  24.0f, new[] { ("Tree_Oak_A", 0f, 0f, 1.08f), ("Tree_Oak_B", -2.8f, -2.4f, 0.85f), ("Bush_A", 2.2f, 1.8f, 1.02f) }),
                (-53.5f, -25.0f, new[] { ("Tree_Pine_A", 0f, 0f, 1.06f), ("Tree_Oak_A", 2.8f, -2.1f, 0.82f), ("Bush_A", -2.0f, 2.2f, 0.96f) }),
                (-57.0f, -35.5f, new[] { ("Tree_Pine_B", 0f, 0f, 1.14f), ("Tree_Pine_A", -2.5f, 2.8f, 0.84f) }),
                (-46.5f,  13.5f, new[] { ("Tree_Oak_B", 0f, 0f, 0.90f), ("Bush_A", -1.8f, -1.7f, 1.05f), ("Bush_A", 2.1f, 1.4f, 0.84f) }),
                ( 46.5f, -16.5f, new[] { ("Tree_Oak_B", 0f, 0f, 0.92f), ("Bush_A", 1.9f, -1.6f, 1.05f), ("Bush_A", -2.0f, 1.5f, 0.85f) }),
                // 南北阵营两翼侧缘自然树木边框
                (-35.0f,  52.5f, new[] { ("Tree_Oak_A", 0f, 0f, 1.02f), ("Bush_A", 2.4f, -1.5f, 1.05f), ("Bush_A", -2.2f, -1.2f, 0.82f) }),
                ( 34.0f,  51.5f, new[] { ("Tree_Oak_B", 0f, 0f, 0.98f), ("Tree_Pine_A", 2.8f, 1.8f, 0.86f), ("Bush_A", -2.0f, -1.6f, 0.95f) }),
                (-35.0f, -52.5f, new[] { ("Tree_Pine_A", 0f, 0f, 1.04f), ("Bush_A", 2.2f, 1.6f, 1.02f) }),
                ( 36.5f, -52.0f, new[] { ("Tree_Pine_B", 0f, 0f, 1.06f), ("Tree_Oak_B", -2.8f, 1.5f, 0.80f), ("Bush_A", 1.8f, 2.1f, 0.90f) }),
            };
            int grovePlaced = 0;
            foreach (var grove in naturalGroves)
            {
                foreach (var (gid, dx, dz, gsc) in grove.items)
                {
                    float tx = grove.gx + dx, tz = grove.gz + dz;
                    int idx = o.Count;
                    o.Add(new Place(gid, tx, tz, Jitter(tx, tz, 180f), gsc));
                    tiers.Add(TierOf(gid));
                    bool okG = false;
                    for (int ring = 0; ring <= 4 && !okG; ring++)
                    {
                        int steps = ring == 0 ? 1 : 8;
                        for (int st = 0; st < steps && !okG; st++)
                        {
                            float ang = (st * 45f + ring * 22.5f) * Mathf.Deg2Rad;
                            float px = tx + Mathf.Cos(ang) * ring * 0.9f;
                            float pz = tz + Mathf.Sin(ang) * ring * 0.9f;
                            if (!FreeGrove(idx, px, pz)) continue;
                            var pq = o[idx]; pq.x = px; pq.z = pz; pq.ox = px; pq.oz = pz; pq.yaw = Jitter(px, pz, 180f); o[idx] = pq;
                            okG = true;
                        }
                    }
                    if (okG)
                    {
                        placed.Add(idx);
                        grovePlaced++;
                    }
                    else
                    {
                        o.RemoveAt(idx);
                        tiers.RemoveAt(idx);
                    }
                }
            }

            int unusedPool = 0;
            for (int i = 0; i < n; i++) if (!used[i]) unusedPool++;
            var keep = new List<Place>();
            foreach (int i in placed) keep.Add(o[i]);
            foreach (var line in report) Debug.Log("[Props] 小景 " + line);
            Debug.Log($"[Props] 构图：{n} 件 → {keep.Count} 件（{Vigs.Length} 处小景；配方摆上 {pulled} 件，自然战场林木增补 {grovePlaced} 件，挤不下放弃 {dropped} 件，配方外去掉 {unusedPool} 件）");
            return keep.ToArray();
        }

        static Vector2 Rotate(Vector2 v, float deg)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        public static readonly Place[] LayoutRaw =
        {
            // ── 中场高台火盆装饰（彻底让出 112×112 主战场双路、战旗高台、双补给营与 8 块草丛视野）
            new("Campfire",  14.5f,  48.0f, 0f, 1.15f), new("Rock_B",  16.4f,  48.8f, 25f, 0.75f),
            new("Campfire", -14.5f,  48.0f, 0f, 1.15f), new("Rock_B", -16.4f,  48.8f, 110f, 0.75f),
            new("Campfire",  14.5f, -48.0f, 0f, 1.15f), new("Rock_B",  16.4f, -48.8f, 210f, 0.75f),
            new("Campfire", -14.5f, -48.0f, 0f, 1.15f), new("Rock_B", -16.4f, -48.8f, 300f, 0.75f),

            // ── 外环两翼崖边断拱遗迹群 & 丰满植被（位于 |x|>=54.5，为 1.4× 地图双路让出宽阔信道）
            new("Ruined_Arch",  54.2f, -10.5f, -55f, 1.05f), new("Cliff_Cluster",  55.5f, -14.8f,  30f, 0.92f),
            new("Tree_Oak_A",   53.8f, -19.5f, 0f, 0.90f),   new("Bush_A",        54.5f,  -6.5f,   0f, 0.80f),
            new("Ruined_Arch", -54.8f, -11.5f, 125f, 1.05f), new("Cliff_Cluster", -56.2f, -16.0f, -45f, 0.92f),
            new("Tree_Oak_B",  -54.5f,  21.5f,  40f, 0.90f), new("Bush_A",       -54.2f,  -5.2f,  80f, 0.80f),
            // 两翼前后外缘点缀小树丛
            new("Tree_Oak_B",   55.0f,  28.5f,  25f, 0.92f), new("Rock_B",  56.0f,  22.5f,  40f, 0.88f), new("Bush_A",  54.5f,  32.5f, 0f, 0.80f),
            new("Tree_Pine_A", -54.5f, -25.5f,  15f, 0.90f), new("Rock_B", -55.8f, -21.8f,  90f, 0.88f), new("Bush_A", -54.2f, -30.5f, 50f, 0.80f),
            new("Tree_Oak_A",   45.5f,  46.0f,  40f, 0.90f), new("Rock_A",  49.5f,  42.5f,  15f, 0.80f), new("Bush_A",  42.0f,  50.5f, 20f, 0.75f),
            new("Tree_Oak_B",  -38.5f,  48.5f,  95f, 0.88f), new("Rock_B", -43.5f,  45.5f,  60f, 0.78f), new("Bush_A", -47.5f,  50.0f, 120f, 0.75f),
            new("Tree_Pine_B",  44.5f, -45.5f,  10f, 0.92f), new("Rock_B",  39.5f, -48.0f, 140f, 0.78f), new("Tree_Oak_A", 49.5f,-42.5f, 65f, 0.90f),
            new("Tree_Pine_A", -41.5f, -46.5f,  80f, 0.90f), new("Rock_A", -47.5f, -44.0f,  45f, 0.82f),

            // ── 左右大桥迎宾骑士火盆雕像（正脸与火盆斜迎中心与前排镜头）
            new("KnightStatue_Brazier",  54.8f, -12.5f, -55f, 1.12f), new("KnightStatue_Brazier",  58.5f, 14.5f, -55f, 1.10f),
            new("KnightStatue_Brazier", -55.5f,  1.5f,  40f, 1.10f), new("KnightStatue_Brazier", -55.5f, 13.0f,  55f, 1.10f),

            // ── 右侧布景带（-X, -58..-80）：童话村庄、教堂、牧场、悬崖哨塔、卡通大风车
            new("Well", -71.5f, 2.8f, 0f), new("Market_Stall", -63.5f, 12.5f, 200f), new("Barrels_Crates", -59.0f, 15.8f, 35f), new("Wagon_Supply", -60.5f, -1.5f, 30f),
            new("Cottage_B", -62.0f, -10.5f, 220f, 1.0f), new("Woodpile", -58.5f, -16.8f, 130f, 0.90f), new("Cottage_B", -63.5f, 22.0f, 120f), new("Cottage_C", -76.5f, 16.5f, 160f),
            new("Woodpile", -78.2f, 9.0f, 90f), new("Haystack", -76.5f, 24.0f, 0f, 0.95f),
            new("Chapel", -75.5f, -5.0f, 75f), new("Wall_Stone", -73.0f, -13.2f, 0f), new("Bush_A", -78.5f, -13.2f, 40f, 0.65f),
            new("Wall_Stone", -72.2f, -19.5f, 90f, 1.55f), new("Wall_Stone", -72.2f, -27.2f, 90f, 1.55f), new("Wall_Stone", -72.2f, -34.8f, 90f, 1.55f),
            new("Wall_Stone", -76.8f, -17.0f, 0f, 1.55f), new("Wall_Stone", -76.8f, -37.2f, 180f, 1.55f),
            new("Sheep_Flock", -76.8f, -23.5f, 30f), new("Sheep_Flock", -76.2f, -32.0f, 150f, 0.95f),
            new("Haystack", -62.0f, -21.0f, 40f, 0.90f), new("Tree_Oak_A", -62.0f, -30.5f, 0f, 0.90f), new("Bush_A", -58.8f, -25.2f, 60f, 0.75f),
            // 右后古堡峭崖：哨塔 + 悬崖巨岩群 + 松树
            new("Watchtower_Ruin", -68.5f, -48.5f, 200f, 1.12f), new("Cliff_Cluster", -76.8f, -50.0f, -60f, 1.12f), new("Cliff_Cluster", -59.5f, -52.0f, 20f, 0.95f),
            new("Rock_A", -58.8f, -41.0f, 30f), new("Rock_B", -78.0f, -44.2f, 10f), new("Rock_B", -65.5f, -60.5f, 160f),
            new("Tree_Pine_A", -75.5f, -61.0f, 0f), new("Tree_Pine_B", -59.5f, -62.5f, 70f, 0.85f),
            // 右前梯田：新卡通暖木风车 + 麦田 + 草垛
            // 12-09：风车原在 (-76.5, 43)——山丘外侧约 40° 的陡坡、离边沿 5.5 码（边沿下坠区），底座三成埋进坡里切出的小平台；挪到山顶平处
            new("Windmill", -71.0f, 45.0f, 20f, 1.08f), new("Haystack", -66.5f, 41.5f, 0f), new("Tree_Oak_B", -59.0f, 62.5f, 30f, 0.85f),

            // ── 左侧布景带（+X, 60..80）：深谷河道、双拱石桥、叠瀑高峰悬崖与秋林
            new("Bridge_Stone", BoardMap.RiverX(BoardMap.BridgeZ), BoardMap.BridgeZ, 0f, 1.65f),
            new("Jetty_Boat", 62.8f, 30.5f, 90f, 1.10f), new("Barrels_Crates", 58.8f, 33.2f, 110f), new("Bush_A", 58.5f, 27.0f, 0f, 0.75f),
            new("Tree_Oak_A", 53.5f, -28.0f, 0f), new("Rock_B", 56.5f, -35.0f, 70f, 0.65f),
            new("Tree_Oak_B", 57.0f, 51.5f, 60f, 0.90f),
            new("Woodpile", 75.5f, 15.0f, 200f), new("Tree_Pine_A", 77.0f, 22.8f, 20f, 0.85f), new("Bush_A", 75.5f, -7.5f, 0f, 0.80f), new("Rock_B", 76.2f, -14.0f, 120f, 0.80f),
            // 左后叠瀑高峰悬崖岩群 + 松林红枫
            new("Cliff_Cluster", 74.2f, -51.5f, 45f, 1.12f), new("Cliff_Cluster", 62.0f, -56.0f, -20f, 0.95f),
            new("Tree_Pine_B", 74.5f, -47.0f, 0f), new("Tree_Pine_A", 71.2f, -37.5f, 40f, 0.95f), new("Tree_Oak_B", 76.0f, -29.0f, 120f, 0.95f),
            new("Rock_A", 71.0f, -59.5f, 30f, 0.85f), new("Bush_A", 70.0f, -24.5f, 0f, 0.85f), new("Tree_Pine_A", 77.5f, -63.5f, 80f, 0.85f),
            new("Tree_Pine_B", 77.8f, -18.5f, 200f, 0.85f), new("Rock_B", 79.0f, -24.2f, 40f, 0.65f),
            // 左前立石小丘：立石圈 + 松树
            new("Standing_Stones", 73.5f, 49.0f, 0f), new("Tree_Pine_A", 77.5f, 61.5f, 0f, 0.90f), new("Tree_Pine_B", 77.0f, 38.0f, 60f, 0.85f), new("Bush_A", 72.0f, 43.0f, 90f, 0.75f),

            // ── 南侧蓝军王国宏大外营地（z = +59..+67；主堡门楼已迁至 MOBA 主战核心 (0,49)）
            new("std:kingdom", 10.5f, 59.5f, 22f, 1.12f),
            new("Wall_Stone", -11.5f, 64.0f, 0f, 1.25f), new("Wall_Stone", 7.5f, 64.0f, 0f, 1.25f),
            new("Tent_Kingdom_B", -17.5f, 63.5f, 180f, 1.08f), new("Barrels_Crates", -23.5f, 65.0f, 150f, 0.95f),
            new("proc:pavilion", -30.0f, 63.2f, 165f, 1.05f), new("proc:pavilion", -39.0f, 62.6f, 195f, 0.98f), new("Campfire", -34.2f, 58.5f, 0f),
            new("Woodpile", -34.2f, 66.8f, 180f, 0.90f), new("Barrels_Crates", -44.8f, 59.5f, 60f, 0.90f),
            new("Weapon_Rack", 13.5f, 59.0f, 180f), new("Weapon_Rack", 19.5f, 58.8f, 170f, 0.98f), new("proc:pavilion", 16.5f, 64.5f, 190f, 1.0f),
            new("Barrels_Crates", 24.5f, 64.0f, 20f), new("Wagon_Supply", 30.2f, 60.8f, 100f),
            new("Archery_Target", 39.8f, 63.0f, 180f), new("Haystack", 45.5f, 65.2f, 0f, 0.85f), new("Barrels_Crates", 46.8f, 60.2f, 80f, 0.80f),
            new("Tree_Oak_A", -50.8f, 63.8f, 80f, 0.85f), new("Bush_A", -55.0f, 58.2f, 30f, 0.75f),

            // ── 北侧红军部落宏大外营地（z = -59..-67；主堡要塞已迁至 MOBA 主战核心 (0,-49)）
            new("std:clan", -10.5f, -59.5f, 22f, 1.12f),
            new("Cliff_Cluster", 16.5f, -64.5f, 25f, 0.92f), new("Cliff_Cluster", -7.0f, -64.8f, -30f, 0.88f),
            new("Tent_Clan_A", -16.5f, -62.5f, -15f, 1.05f), new("Campfire", -23.0f, -59.8f, 0f), new("Tent_Clan_A", -30.0f, -61.5f, 10f, 1.0f),
            new("Tent_Clan_A", 23.0f, -62.5f, 10f, 1.05f), new("Campfire", 30.0f, -59.2f, 0f), new("Woodpile", 28.5f, -63.2f, 20f),
            new("Palisade_Clan", -43.0f, -66.0f, 0f, 1.08f), new("Palisade_Clan", -34.5f, -67.2f, 0f, 1.08f), new("Palisade_Clan", 34.0f, -66.5f, 0f, 1.08f), new("Palisade_Clan", 43.0f, -66.0f, 0f, 1.08f),
            new("Tent_Clan_A", 39.0f, -60.5f, 20f, 0.95f), new("Woodpile", -38.5f, -60.0f, 0f, 0.90f), new("Rock_B", 13.5f, -66.5f, 0f, 0.75f),
            new("Tree_Dead", -51.5f, -60.5f, 30f), new("Tree_Dead", 52.0f, -59.2f, 200f, 0.95f), new("Rock_A", 52.5f, -66.2f, 120f, 0.65f),
        };

        [MenuItem("WarTable/4 摆放布景")]
        public static void Build()
        {
            // 11-13 查清的一件事（别再“修”它）：布景脚下的平台数据 BoardMap.Pads 是静态变量，只有“1 搭沙盘”会算，重新编译脚本后就是空的；
            // 所以一直以来（包括提交版 v0.2.1112，用 git 里的场景核对过）原件的落点都是按“没压平的原始地形”取的——坡上的原件比自己的平台低
            // （瞭望塔低 45 mm、营地马车低 8 mm），用户审过、定稿的就是这个样子。带上平台数据再摆，瞭望塔会被旁边岩石的低平台拉到山脚、整座埋进山里。
            // → 原件和哥特替换件：明确按“不带平台数据”摆，和定稿逐件一致；未来时代的替换件是新做的，按真实地面（带平台）落地，见下面 Ground()。
            var pads = ComputePads();
            BoardMap.Pads = null;
            float Ground(float gx, float gz) { BoardMap.Pads = pads; float gh = BoardMap.Height(gx, gz); BoardMap.Pads = null; return gh; }
            foreach (var kv in Heights) WTArt.ImportP2(kv.Key, kv.Value);
            ProcProps.ResetCache();
            var board = GameObject.Find(BoardBuilder.Root);
            var old = board ? board.transform.Find(Root) : null;
            if (old) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject(Root).transform;
            if (board) root.SetParent(board.transform, false);
            int n = 0, miss = 0, oaks = 0;
            // 深空孪生件各自的真实占地（x, z, 半径 码）：后摆的那件不许压到先摆的。
            // 构图把小景里的件排得更紧以后，深空版（舰体 / 货运车这类比原件胖）在原地会撞在一起（12-10 巡检查出教堂口两件重叠）
            var tw4 = new List<Vector3>();
            bool Hits4(float hx, float hz, float hr)
            {
                foreach (var t in tw4) if (new Vector2(t.x - hx, t.y - hz).magnitude < (t.z + hr) * 0.85f) return true;
                return false;
            }
            foreach (var p in Layout)
            {
                GameObject go;
                if (p.id == "proc:pavilion")
                {
                    // 程序化圆帐（P2 版帐壁贴图一直碎，见 ProcProps）
                    go = ProcProps.Pavilion(root);
                    go.transform.localRotation = Quaternion.Euler(0, p.yaw, 0);
                    go.transform.localScale = Vector3.one * p.scale;
                }
                else if (p.id.StartsWith("std:"))
                {
                    // 帅旗：程序搭的旗杆 + 飘动旗面（yaw 统一 22°，旗面顺着和篝火烟一样的风向）
                    go = StandardBuilder.Build(p.id.Substring(4), root);
                    go.transform.localRotation = Quaternion.Euler(0, p.yaw, 0);
                    go.transform.localScale = Vector3.one * p.scale;
                }
                else if (p.id.StartsWith("demo:"))
                {
                    // 原型里的道具（和角色同一套纹章，例如两军军旗）：单位是码，按棋子比例缩放
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.Dir}/props/{p.id.Substring(5)}.fbx");
                    if (!src) { miss++; continue; }
                    // FBX 根节点自带旋转 / 缩放（原型 glb 的根变换）：包一层外壳，外壳负责摆放，根节点保持原样
                    go = new GameObject(p.id.Substring(5));
                    go.transform.SetParent(root, false);
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, go.transform);
                    var mat = BoardBuilder.Mat($"M_Demo_{p.id.Substring(5)}", "WarTable/MiniLit");
                    var texDir = $"{DemoFigures.Dir}/props/{p.id.Substring(5)}_tex";
                    if (System.IO.Directory.Exists(texDir))
                        foreach (var f in System.IO.Directory.GetFiles(texDir, "Color_*.png")) mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(f));
                    foreach (var rr0 in inst.GetComponentsInChildren<Renderer>()) rr0.sharedMaterial = mat;
                    go.transform.localRotation = Quaternion.Euler(0, p.yaw, 0);
                    go.transform.localScale = Vector3.one * DemoFigures.Scale * p.scale;
                }
                else
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{p.id}.prefab");
                    if (!pf) { miss++; continue; }
                    go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root);
                    go.transform.localRotation = Quaternion.Euler(0, p.yaw, 0);
                    go.transform.localScale = Vector3.one * p.scale;
                }
                // 新水口已有整片层岩，旧的光滑装饰石只保留为埋在岩层里的碎石。
                if (p.z < -36 && p.x > 65 && p.x < 75 && p.z > -53)
                {
                    if (p.id=="Cliff_Cluster") go.transform.localScale=Vector3.one*.44f;
                    if (p.id=="Rock_A" || p.id=="Rock_B") go.transform.localScale=Vector3.one*.2f;
                }
                // 落地：脚印范围内取地面最低点再压 1 mm，坡上不悬空
                var b = go.GetComponentInChildren<Renderer>() ? Bounds(go) : new Bounds(Vector3.zero, Vector3.one * 0.02f);
                // 12-09：树按树干附近取样（原来按树冠外沿取最低点，坡上整棵树被埋下去 2~6 码）
                float rk = p.id.StartsWith("Tree_") ? 0.3f : 0.8f;
                float r = p.id.StartsWith("std:") ? 2.2f : p.id == "proc:pavilion" ? 2.3f : Mathf.Max(b.extents.x, b.extents.z) / BoardMap.Yard * rk;
                float y = float.MaxValue;
                for (int k = 0; k < 13; k++)
                {
                    float a = k * Mathf.PI * 2 / 12, rr = k == 12 ? 0 : r;
                    y = Mathf.Min(y, BoardMap.Height(p.x + Mathf.Cos(a) * rr, p.z + Mathf.Sin(a) * rr));
                }
                // 石桥：桥墩稳落两岸（保证净高跨过水体，不溺入新峡谷河水）
                if (p.id == "Bridge_Stone") y = Mathf.Max(BoardMap.WaterLevel + 0.15f, Mathf.Min(BoardMap.Height(p.x - r, p.z), BoardMap.Height(p.x + r, p.z)));
                // 栈桥小船：船底吃水在水面下一点
                if (p.id == "Jetty_Boat") y = BoardMap.WaterLevel - 0.35f;
                go.transform.localPosition = new Vector3(p.x * BoardMap.Yard, y * BoardMap.Yard - 0.001f, p.z * BoardMap.Yard);
                n++;
                // 各时代的孪生件（11-12 扩成多时代）：哥特 = 1，未来 = 3；未来时代另外藏掉树 / 灌木 / 草垛 / 羊群（月面上没有）
                string gid = Gothic.TryGetValue(p.id, out var g0) ? g0 : p.id.StartsWith("Tree_Oak") && (oaks++ % 2 == 0) ? "Tree_Dead" : null;
                string fid = Future.TryGetValue(p.id, out var f0) ? f0 : null;
                if (fid != null && p.z < -15f && FutureSwarmSide.TryGetValue(fid, out var fsw) && AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{fsw}.prefab")) fid = fsw;
                var replaced = new List<int>();
                string mid = Modern.TryGetValue(p.id, out var m0) ? m0 : null;
                // 现代时代的改位：id "=" 按对照表换；"" = 这一处不放（原件藏起来）；别的 = 换成指定的件
                Place? ms = ModernSpot.TryGetValue((p.id, p.ox, p.oz), out var ms0) ? ms0 : (Place?)null;
                if (ms != null && ms.Value.id != "=") mid = ms.Value.id;
                // 深空（4）：对照表 → 远侧换矿帮版 → 个别位置另外指定
                string sid = Space.TryGetValue(p.id, out var s0) ? s0 : null;
                if (sid != null && p.z < -52f && SpaceRedSide.TryGetValue(sid, out var srs)) sid = srs;   // 最远一排红方矿帮营地；其余为星枪团基地
                if (SpaceAt.TryGetValue((p.id, p.ox, p.oz), out var sat)) sid = sat;
                foreach (var (era, tid) in new[] { (1, gid), (2, mid), (3, fid), (4, sid) })
                {
                    if ((era == 2 || era == 4) && tid == "") { replaced.Add(era); continue; }
                    var tpf = tid != null ? AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{tid}.prefab") : null;
                    if (!tpf) continue;
                    // 未来时代的孪生件比原件胖的（细长木栅栏 → 蜂巢塔）：换个位置，或者这一处不放（原件照样藏起来）
                    (float x, float z)? spot = null;
                    if (era == 3 && FutureSpot.TryGetValue((p.id, p.ox, p.oz), out spot) && spot == null) { replaced.Add(3); continue; }
                    var tw = (GameObject)PrefabUtility.InstantiatePrefab(tpf, root);
                    tw.name = tid + "_for_" + p.id;
                    tw.transform.SetLocalPositionAndRotation(go.transform.localPosition, go.transform.localRotation);
                    // 未来时代的替换件：站在真实地面上（原件所在的平台顶面，压 1 mm）。不能照搬原件的高度——原件在坡上是半埋的（见 Build 开头），
                    // 货运车照搬马车的位置，车轮全埋在地里（11-13 近拍查出）
                    if (era == 3)
                    {
                        float tx = spot != null ? spot.Value.x : p.x, tz = spot != null ? spot.Value.z : p.z;
                        tw.transform.localPosition = new Vector3(tx * BoardMap.Yard, Ground(tx, tz) * BoardMap.Yard - 0.001f, tz * BoardMap.Yard);
                    }
                    tw.transform.localScale = Vector3.one * p.scale * (era == 3 && FutureScale.TryGetValue(p.id, out float fsc) ? fsc : era == 2 && ModernScale.TryGetValue(p.id, out float msc) ? msc : 1f);
                    if (era == 2)   // 现代的替换件同理：站在真实地面上；改了位的按 ModernSpot 摆
                    {
                        if (ms != null) PlaceModern(tw, tid, ms.Value.x, ms.Value.z, ms.Value.yaw, ms.Value.scale, Ground);
                        else PlaceModern(tw, tid, p.x, p.z, p.yaw, tw.transform.localScale.x, Ground);
                    }
                    if (era == 4)   // 深空的替换件：和现代一样站在真实地面上（模型都不带底板）
                    {
                        // 前进基地的几栋大件沿用现代风格排好的位置和朝向（ModernSpot 里按对照表换的那几项：指挥所、三栋长条营房、发电机、货箱）——
                        // 居住舱和板房一样是长条，照原件农舍的朝向摆会歪七扭八
                        bool useSpot = ms != null && ms.Value.id == "=" && SpaceSpotFrom.Contains(p.id);
                        float sx = useSpot ? ms.Value.x : p.x, sz = useSpot ? ms.Value.z : p.z, syaw = useSpot ? ms.Value.yaw : p.yaw;
                        float sScale = p.scale * (SpaceScale.TryGetValue(p.id, out float ssc) ? ssc : 1f);
                        // 替换件按真实包围盒定占地（FootRadius 只量一个网格，舰体 / 货箱这类拼装件量小了）：
                        // 构图挪动后原地可能压到麦田 / 河 / 路，或坡上放不平 → 5 码内挑一处干净且最平的
                        tw.transform.localScale = Vector3.one * sScale;
                        tw.transform.localRotation = Quaternion.Euler(0f, syaw, 0f);
                        var tb = Bounds(tw);
                        float rb = Mathf.Max(tb.extents.x, tb.extents.z) / BoardMap.Yard;
                        float bestCost = BadTw(sx, sz, rb * 0.8f) || Hits4(sx, sz, rb * 0.8f) ? float.MaxValue : FlatGap(sx, sz, rb * 0.7f, Ground);
                        if (bestCost > 0.3f)
                        {
                            float ox0 = sx, oz0 = sz;
                            for (int ring = 1; ring <= 10; ring++)
                                for (int k = 0; k < 12; k++)
                                {
                                    float ang = (k * 30f + ring * 15f) * Mathf.Deg2Rad;
                                    float tx2 = ox0 + Mathf.Cos(ang) * ring * 0.5f, tz2 = oz0 + Mathf.Sin(ang) * ring * 0.5f;
                                    if (BadTw(tx2, tz2, rb * 0.8f) || Hits4(tx2, tz2, rb * 0.8f)) continue;
                                    float cost = FlatGap(tx2, tz2, rb * 0.7f, Ground) + ring * 0.02f;   // 同样平就选近的
                                    if (cost < bestCost) { bestCost = cost; sx = tx2; sz = tz2; }
                                }
                        }
                        PlaceModern(tw, tid, sx, sz, syaw, sScale, Ground);
                        tw4.Add(new Vector3(sx, sz, rb));
                    }
                    tw.AddComponent<WarTable.Game.EraOnly>().era = era;
                    tw.SetActive(false);
                    replaced.Add(era);
                }
                if (FutureHidden.Any(h => p.id.StartsWith(h)) && !replaced.Contains(3)) replaced.Add(3);
                if (FutureHidden.Any(h => p.id.StartsWith(h)) && !replaced.Contains(4)) replaced.Add(4);   // 深空同样没有树 / 草垛 / 羊 / 小船：没做出替换件的也藏起来
                if (replaced.Count > 0) { var eo = go.AddComponent<WarTable.Game.EraOnly>(); eo.era = -1; eo.replacedIn = replaced.ToArray(); }   // 原件：在这些时代藏起来
            }
            // 现代时代另外加的布景和水泥停车坪
            foreach (var e in ModernExtra)
            {
                var epf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{e.id}.prefab");
                if (!epf) continue;
                var ex = (GameObject)PrefabUtility.InstantiatePrefab(epf, root);
                ex.name = e.id + "_extra";
                PlaceModern(ex, e.id, e.x, e.z, e.yaw, e.scale, Ground);
                ex.AddComponent<WarTable.Game.EraOnly>().era = 2; ex.SetActive(false);
            }
            {
                // （试过给卡车铺水泥停车坪：地形只在旧马车脚下压了 2 码的小平台，7 码的坪四周悬空近 1 cm，又不能为现代一个时代去改所有时代共用的地形 → 不铺）
                var oldPads = board ? board.transform.Find("ModernPads") : null;
                if (oldPads) Object.DestroyImmediate(oldPads.gameObject);
            }
            BoardMap.Pads = pads;   // 之后的东西（未来时代的碎石 / 水晶芽 / 地灯）要贴着真实地面，用带平台的高度
            // 新版欧美卡通 Windmill 自带完整四叶大风轮，不再额外叠挂旧程序木框白条叶片
            if (board) AmbientBuilder.Build(board.transform);
            // 11-12 用户：“注意别把场景做得太空” → 未来时代自己的地面散布（碎石、水晶芽、太阳能田）和巡逻无人机
            if (board) { ScatterBuilder.BuildFuture(board.transform); AmbientBuilder.BuildFuture(board.transform); }
            // 未来时代：草丛、篝火的烟和火、飞鸟都不出现（挂 EraOnly：原件、在时代 3 藏起来）
            if (board)
                foreach (var nm in new[] { "Scatter", "Ambient" })
                {
                    var grp = board.transform.Find(nm); if (!grp) continue;
                    foreach (Transform t in grp) { var eo = t.GetComponent<WarTable.Game.EraOnly>() ?? t.gameObject.AddComponent<WarTable.Game.EraOnly>(); eo.era = -1; eo.replacedIn = new[] { 3, 4 }; }   // 深空（4）同样不要草丛、烟火、飞鸟
                }
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log($"[PropBuilder] 摆放 {n}，缺模型 {miss}");
        }

        /// <summary>
        /// 摆一件现代时代的布景：位置 / 朝向 / 大小按给的来；落地 = 脚下的真实地面（带平台）。占地大的件（板房 10 码长）在缓坡上取“中心和四周一圈里最低的那个”，
        /// 但最多比中心低 1.5 mm（不然坡陡的地方整栋埋进去）；自带垫板的（ModernSink）把垫板埋掉。
        /// </summary>
        static void PlaceModern(GameObject go, string id, float x, float z, float yaw, float scale, System.Func<float, float, float> ground)
        {
            go.transform.localRotation = Quaternion.Euler(0, yaw + (ModernYawFix.TryGetValue(id, out float fix) ? fix : 0f), 0);
            go.transform.localScale = Vector3.one * scale;
            var b = Bounds(go);
            float r = Mathf.Max(b.extents.x, b.extents.z) / BoardMap.Yard * 0.7f, c = ground(x, z), lo = c;
            for (int k = 0; k < 8; k++) lo = Mathf.Min(lo, ground(x + Mathf.Cos(k * Mathf.PI / 4) * r, z + Mathf.Sin(k * Mathf.PI / 4) * r));
            float y = Mathf.Max(lo, c - 0.15f) - 0.1f;
            y -= (ModernSink.TryGetValue(id, out float sink) ? sink : 0f) * scale;
            go.transform.localPosition = new Vector3(x * BoardMap.Yard, y * BoardMap.Yard, z * BoardMap.Yard);
        }

        /// <summary>
        /// 风车叶轮（程序化）：P2 做不好镂空的格栅叶片，所以塔身用 P2、叶片在这里搭——
        /// 四根主梁 + 每片一副木格栅 + 一半蒙奶油色帆布，挂 Spin 慢慢转（场景要有动感）。
        /// 轮毂位置 = 塔身包围盒的正面上部（风车模型的轴头朝正面）。
        /// </summary>
        public static Vector3 HubLocal = new Vector3(0f, 0.82f, 0.5f);   // 相对包围盒（x 居中，y 高度比例，z 正面比例）

#if false
        static void AddSails(Transform mill)
        {
            // 轴头位置：量过 P2 风车模型——顶盖屋脊沿本地 Z，轴头从 +Z 山墙伸出，中心在 (0, 0.78h, 0.32h)。
            // （之前按“离塔心最远的点”找，挑中了屋檐角，叶轮装到塔身侧面、穿过屋顶。）叶轮再往前让 0.03h，转起来不碰屋檐和塔身。
            var mf = mill.GetComponentInChildren<MeshFilter>();
            var toMill = mill.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var v in mf.sharedMesh.vertices) { var q = toMill.MultiplyPoint3x4(v); minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); }
            float h = maxY - minY;
            var hub = new GameObject("Sails").transform;
            hub.SetParent(mill, false);
            hub.localPosition = new Vector3(0f, minY + h * 0.78f, h * (0.322f + 0.03f));
            hub.localRotation = Quaternion.LookRotation(Vector3.forward, Vector3.up) * Quaternion.Euler(-8f, 0, 0);   // 轴略上仰，像真风车
            float len = h * 0.44f, w = len * 0.22f;
            // 轴：从轴头伸到叶轮
            var axle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(axle.GetComponent<Collider>());
            axle.name = "Axle";
            axle.transform.SetParent(hub, false);
            axle.transform.localRotation = Quaternion.Euler(90, 0, 0);
            axle.transform.localPosition = new Vector3(0, 0, -h * 0.02f);
            axle.transform.localScale = new Vector3(h * 0.03f, h * 0.025f, h * 0.03f);
            var go = new GameObject("Blades");
            go.transform.SetParent(hub, false);
            go.AddComponent<MeshFilter>().sharedMesh = SailMesh(len, w);
            var mr = go.AddComponent<MeshRenderer>();
            var wood = BoardBuilder.Mat("M_SailWood", "WarTable/MiniLit", m => { m.SetColor("_BaseColor", new Color(0.42f, 0.29f, 0.18f)); m.SetFloat("_Gloss", 0.1f); });
            mr.sharedMaterials = new[]
            {
                wood,
                BoardBuilder.Mat("M_SailCloth", "WarTable/MiniLit", m => { m.SetColor("_BaseColor", new Color(0.74f, 0.66f, 0.5f)); m.SetFloat("_Gloss", 0.02f); m.SetFloat("_Cull", 0); }),
            };
            axle.GetComponent<MeshRenderer>().sharedMaterial = wood;
            go.AddComponent<Spin>();
        }

        static Mesh SailMesh(float len, float w)
        {
            var v = new List<Vector3>(); var t0 = new List<int>(); var t1 = new List<int>();
            void Box(Vector3 c, Vector3 half, Quaternion q, List<int> tri)
            {
                int s = v.Count;
                for (int i = 0; i < 8; i++) v.Add(c + q * Vector3.Scale(half, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                int[] f = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
                for (int k = 0; k < 24; k += 4) { tri.AddRange(new[] { s + f[k], s + f[k + 1], s + f[k + 2], s + f[k], s + f[k + 2], s + f[k + 3] }); }
            }
            float bar = w * 0.07f;
            Box(Vector3.zero, new Vector3(bar * 2.2f, bar * 2.2f, bar * 2f), Quaternion.identity, t0);   // 轮毂
            for (int a = 0; a < 4; a++)
            {
                var q = Quaternion.Euler(0, 0, a * 90f + 8f);
                Box(q * new Vector3(0, len * 0.5f, 0), new Vector3(bar, len * 0.5f, bar), q, t0);         // 主梁
                // 格栅：两根边框 + 横档
                Box(q * new Vector3(w, len * 0.6f, 0), new Vector3(bar * 0.6f, len * 0.4f, bar * 0.6f), q, t0);
                for (int k = 0; k <= 6; k++)
                {
                    float y = len * 0.2f + len * 0.8f * k / 6f;
                    Box(q * new Vector3(w * 0.5f, y, 0), new Vector3(w * 0.5f, bar * 0.5f, bar * 0.5f), q, t0);
                }
                // 帆布：格栅后面一层薄布
                Box(q * new Vector3(w * 0.5f, len * 0.6f, -bar), new Vector3(w * 0.48f, len * 0.39f, bar * 0.15f), q, t1);
            }
            var m = new Mesh { name = "WindmillSails" };
            m.SetVertices(v); m.subMeshCount = 2; m.SetTriangles(t0, 0); m.SetTriangles(t1, 1);
            m.RecalculateNormals(); m.RecalculateBounds();
            string path = "Assets/_WarTable/Art/Generated/WindmillSails.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
#endif

        static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            b.center -= go.transform.position;
            return b;
        }
            // ---------------------------------------------------------------- 占地 / 穿模巡检

        public struct Foot { public string id; public Vector2 c; public float r; }
        static readonly Dictionary<string, float> footCache = new();

        /// <summary>落地部分（模型底部 20% 高度内）的半径（码，未乘摆放缩放）。草簇、麦田据此避开布景件。</summary>
        public static float FootRadius(string id)
        {
            if (footCache.TryGetValue(id, out var fr)) return fr;
            float r = id.StartsWith("std:") ? 2.2f : id == "proc:pavilion" ? 2.3f : 1f;
            if (!id.StartsWith("demo:") && !id.StartsWith("std:") && !id.StartsWith("proc:"))
            {
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{id}.prefab");
                var mf = pf ? pf.GetComponentsInChildren<MeshFilter>(true) : null;
                if (mf != null && mf.Length > 0)
                {
                    var f = mf[mf.Length - 1];
                    var m = pf.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
                    var vs = f.sharedMesh.vertices;
                    float minY = float.MaxValue, maxY = float.MinValue;
                    foreach (var v in vs) { var q = m.MultiplyPoint3x4(v); minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); }
                    float best = 0f;
                    foreach (var v in vs) { var q = m.MultiplyPoint3x4(v); if (q.y < minY + (maxY - minY) * 0.2f) best = Mathf.Max(best, new Vector2(q.x, q.z).magnitude); }
                    r = best / BoardMap.Yard;
                }
            }
            footCache[id] = r;
            return r;
        }

        /// <summary>布景件脚下的平台：半径 = 底座半径，高度 = 不带平台时中心的地面高度。石桥、栈桥不垫（跨河 / 在水里）。</summary>
        public static Vector4[] ComputePads()
        {
            BoardMap.Pads = null;
            var o = new List<Vector4>();
            // 现代时代另加的沙袋 / 路障 / 货箱：脚下也压一块小平台（构图挪走了旁边的大件以后，它们站在坡上会一半悬空）。
            // 放在最前：BoardMap.Height 里后面的平台盖过前面的，主件自己的平顶不能被旁边的沙袋改掉
            foreach (var e in ModernExtra)
                o.Add(new Vector4(e.x, e.z, Mathf.Max(0.8f, FootRadius(e.id) * e.scale), BoardMap.Height(e.x, e.z)));
            foreach (var f in Footprints())
            {
                if (f.id == "Bridge_Stone" || f.id == "Jetty_Boat") continue;
                o.Add(new Vector4(f.c.x, f.c.y, Mathf.Max(0.8f, f.r), BoardMap.Height(f.c.x, f.c.y)));
            }
            return o.ToArray();
        }

        public static List<Foot> Footprints()
        {
            footCache.Clear();
            var o = new List<Foot>();
            foreach (var p in Layout) o.Add(new Foot { id = p.id, c = new Vector2(p.x, p.z), r = FootRadius(p.id) * p.scale });
            return o;
        }

        static readonly string[] MayTouchRoad = { "Wagon_Supply", "Bridge_Stone", "Market_Stall", "banner", "Jetty_Boat" };

        /// <summary>
        /// 穿模巡检（菜单 WarTable/5）：把每件布景（用 LOD1）和每个棋子（按当前姿势烘焙）的三角面采样成 0.35 码的体素，
        /// 两件东西共用体素 = 互相插进去了；另查出框、压河、压路、压麦田。返回报告文本（空 = 全部通过）。
        /// </summary>
        /// <summary>陷地 / 悬空检查是否连原件和哥特替换件一起查（默认只查未来时代的替换件，见 ClipAudit 里的说明）。</summary>
        public static bool AuditSinkAll = false;

        [MenuItem("WarTable/5 穿模巡检")]
        public static void ClipAuditMenu() => Debug.Log("[ClipAudit]\n" + ClipAudit());

        public static string ClipAudit()
        {
            var board = GameObject.Find(BoardBuilder.Root);
            var toBoard = board.transform.worldToLocalMatrix;
            BoardMap.Pads = ComputePads();   // 平台数据重启 / 重新编译后会丢（见 Build 开头），巡检自己先算一遍
            var items = new List<(string name, Transform t, HashSet<Vector3Int> vox, Bounds b, List<Vector3> pts)>();
            const float V = 0.35f;
            void Add(string name, Transform t, IEnumerable<(Mesh mesh, Matrix4x4 m)> meshes)
            {
                var vox = new HashSet<Vector3Int>(); var pts = new List<Vector3>();
                var b = new Bounds(); bool first = true;
                foreach (var (mesh, m) in meshes)
                {
                    var mm = toBoard * m;
                    var vs = mesh.vertices; var tri = mesh.triangles;
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        Vector3 a = mm.MultiplyPoint3x4(vs[tri[i]]) / BoardMap.Yard, bb = mm.MultiplyPoint3x4(vs[tri[i + 1]]) / BoardMap.Yard, c = mm.MultiplyPoint3x4(vs[tri[i + 2]]) / BoardMap.Yard;
                        foreach (var q in new[] { a, bb, c, (a + bb + c) / 3f, (a + bb) * 0.5f, (bb + c) * 0.5f, (a + c) * 0.5f })
                        {
                            vox.Add(Vector3Int.FloorToInt(q / V)); pts.Add(q);
                            if (first) { b = new Bounds(q, Vector3.zero); first = false; } else b.Encapsulate(q);
                        }
                    }
                }
                if (!first) items.Add((name, t, vox, b, pts));
            }
            var props = board.transform.Find(Root);
            if (props)
                foreach (Transform t in props)
                {
                    var list = new List<(Mesh, Matrix4x4)>();
                    var lg = t.GetComponentInChildren<LODGroup>();
                    var rs = lg ? lg.GetLODs()[Mathf.Min(1, lg.lodCount - 1)].renderers : t.GetComponentsInChildren<Renderer>();
                    foreach (var r in rs) { var mf = r ? r.GetComponent<MeshFilter>() : null; if (mf && mf.sharedMesh) list.Add((mf.sharedMesh, mf.transform.localToWorldMatrix)); }
                    // 风车叶片之类挂在 LOD 外面的程序网格
                    foreach (var mf in t.GetComponentsInChildren<MeshFilter>()) if (!mf.GetComponent<Renderer>() || !lg || System.Array.IndexOf(lg.GetLODs().SelectMany(l => l.renderers).ToArray(), mf.GetComponent<Renderer>()) < 0) list.Add((mf.sharedMesh, mf.transform.localToWorldMatrix));
                    Add(t.name, t, list);
                }
            var armies = board.transform.Find(ArmyPreview.Root);
            if (armies)
                foreach (Transform g in armies)
                    foreach (Transform f in g)
                    {
                        var list = new List<(Mesh, Matrix4x4)>();
                        foreach (var r in f.GetComponentsInChildren<Renderer>())
                        {
                            if (r is SkinnedMeshRenderer sm) { var baked = new Mesh(); sm.BakeMesh(baked, true); list.Add((baked, sm.transform.localToWorldMatrix)); }
                            else if (r.GetComponent<MeshFilter>()) list.Add((r.GetComponent<MeshFilter>().sharedMesh, r.transform.localToWorldMatrix));
                        }
                        Add(g.name, f, list);
                    }
            var sb = new System.Text.StringBuilder();
            int nProps = props ? props.childCount : 0;
            for (int i = 0; i < items.Count; i++)
                for (int j = i + 1; j < items.Count; j++)
                {
                    if (i >= nProps && j >= nProps) continue;    // 棋子之间由布阵间距保证
                    var A = items[i]; var B = items[j];
                    // 11-11：不同时代的布景（原件和它的哥特孪生件）不会同时出现，不算穿插
                    var eA = A.t ? A.t.GetComponent<WarTable.Game.EraOnly>() : null; var eB = B.t ? B.t.GetComponent<WarTable.Game.EraOnly>() : null;
                    if (!WarTable.Game.EraOnly.Coexist(eA, eB)) continue;
                    var ea = A.b; ea.Expand(V * 2);
                    if (!ea.Intersects(B.b)) continue;
                    int shared = 0;
                    foreach (var k in A.vox) if (B.vox.Contains(k)) shared++;
                    // 石墙按长度首尾拼接成一道墙，端头相接是设计如此
                    if (A.name.StartsWith("Wall_Stone") && B.name.StartsWith("Wall_Stone") && shared < 12) continue;
                    if (shared >= 4) sb.AppendLine($"穿插 {A.name}@{Fmt(A.t)} ↔ {B.name}@{Fmt(B.t)}：{shared}");
                }
            // 底座重叠：每件最底下 0.5 码以内的部分投到地面 0.3 码网格，两件底座占同一格 = 土坪 / 底边叠在一起（会闪、会穿）
            var baseCells = new List<HashSet<Vector2Int>>();
            for (int i = 0; i < nProps && i < items.Count; i++)
            {
                var hs = new HashSet<Vector2Int>();
                float y0 = items[i].b.min.y + 0.5f;
                foreach (var q in items[i].pts) if (q.y < y0) hs.Add(new Vector2Int(Mathf.FloorToInt(q.x / 0.3f), Mathf.FloorToInt(q.z / 0.3f)));
                baseCells.Add(hs);
            }
            for (int i = 0; i < baseCells.Count; i++)
                for (int j = i + 1; j < baseCells.Count; j++)
                {
                    if (items[i].name.StartsWith("Wall_Stone") && items[j].name.StartsWith("Wall_Stone")) continue;
                    var e1 = items[i].t ? items[i].t.GetComponent<WarTable.Game.EraOnly>() : null; var e2 = items[j].t ? items[j].t.GetComponent<WarTable.Game.EraOnly>() : null;
                    if (!WarTable.Game.EraOnly.Coexist(e1, e2)) continue;   // 原件和哥特孪生件不同时出现
                    int shared = 0;
                    foreach (var c in baseCells[i]) if (baseCells[j].Contains(c)) shared++;
                    if (shared >= 2) sb.AppendLine($"底座重叠 {items[i].name}@{Fmt(items[i].t)} ↔ {items[j].name}@{Fmt(items[j].t)}：{shared}");
                }
            for (int i = 0; i < nProps && i < items.Count; i++)
            {
                var it = items[i];
                float ground = it.b.min.y + 0.6f;
                int outF = 0, river = 0, road = 0, field = 0;
                foreach (var q in it.pts)
                {
                    if ((Mathf.Abs(q.x) > BoardMap.HalfX - 0.15f || Mathf.Abs(q.z) > BoardMap.HalfZ - 0.15f) && q.y > 0.3f) outF++;
                    if (q.y > ground) continue;
                    if (BoardMap.RiverDistance(q.x, q.z) < BoardMap.RiverHalfWidth) river++;
                    if (BoardMap.RoadDistance(q.x, q.z) < BoardMap.RoadHalfWidth * 0.7f) road++;
                    if (ScatterBuilder.InField(q.x, q.z)) field++;
                }
                bool wet = it.name.StartsWith("Bridge") || it.name.StartsWith("Jetty");
                // 陷地 / 悬空（11-13 加：以前只查物件之间，货运车车轮全埋在地里没查出来）：物件最低点和它脚下的真实地面比。
                // 正常是压进地里 1 mm（0.1 码）；陷下去超过 3 mm、或者底部有一片离地超过 3 mm 都报。
                // 只查未来时代的替换件（AuditSinkAll = true 时全查）：原件和哥特替换件在坡上本来就是半埋的，那是定稿的样子（见 Build 开头），不报
                if (!wet && (AuditSinkAll || it.name.StartsWith("F_") || it.name.StartsWith("M_") || it.name.StartsWith("S_")))
                {
                    float sink = BoardMap.Height(it.b.center.x, it.b.center.z) - it.b.min.y;
                    float gap = 0f; int low = 0, high = 0;
                    foreach (var q in it.pts)
                    {
                        if (q.y > it.b.min.y + 0.25f) continue;     // 只看贴着底面的那一层
                        low++; float g = q.y - BoardMap.Height(q.x, q.z);
                        if (g > 0.3f) { high++; gap = Mathf.Max(gap, g); }
                    }
                    // 现代的卡车 / 集装箱 / 路障 / 靶架是故意把自带的垫板埋进地里的（ModernSink），这部分不算陷地
                    float buried = ModernSink.Where(k => it.name.StartsWith(k.Key)).Select(k => k.Value * it.t.localScale.x).FirstOrDefault();
                    if (sink > 0.3f + buried) sb.AppendLine($"陷地 {it.name}@{Fmt(it.t)}：{sink * 10f:F1} mm");
                    else if (low > 0 && high > low * 0.25f) sb.AppendLine($"悬空 {it.name}@{Fmt(it.t)}：底面 {100 * high / low}% 离地，最多 {gap * 10f:F1} mm");
                }
                if (outF > 3) sb.AppendLine($"出框 {it.name}@{Fmt(it.t)}：{outF}");
                if (river > 3 && !wet) sb.AppendLine($"压河 {it.name}@{Fmt(it.t)}：{river}");
                if (road > 3 && !MayTouchRoad.Any(n => it.name.Contains(n))) sb.AppendLine($"压路 {it.name}@{Fmt(it.t)}：{road}");
                if (field > 3) sb.AppendLine($"压麦田 {it.name}@{Fmt(it.t)}：{field}");
            }
            // 地形网格和摆放表要同步：地形是“1 搭沙盘”按当时的摆放表压出平台的，摆放表改了位置而没重搭地形，公式和网格就对不上
            var terr = board.transform.Find("Terrain") ? board.transform.Find("Terrain").GetComponent<MeshFilter>() : null;
            if (terr && terr.sharedMesh)
            {
                var tv = terr.sharedMesh.vertices; float worst = 0f;
                for (int i = 0; i < tv.Length; i += 23)
                    if (Mathf.Abs(tv[i].x) < (BoardMap.HalfX - 1.5f) * BoardMap.Yard && Mathf.Abs(tv[i].z) < (BoardMap.HalfZ - 1.5f) * BoardMap.Yard)
                        worst = Mathf.Max(worst, Mathf.Abs(BoardMap.Height(tv[i].x / BoardMap.Yard, tv[i].z / BoardMap.Yard) * BoardMap.Yard - tv[i].y));
                if (worst > 0.0005f) sb.AppendLine($"地形网格和摆放表不同步（最大相差 {worst * 1000f:F1} mm）：先跑“1 搭沙盘”再摆放");
            }
            return sb.ToString();
        }

        static string Fmt(Transform t) { var p = t.localPosition / BoardMap.Yard; return $"({p.x:0.#},{p.z:0.#})"; }
    }
}
