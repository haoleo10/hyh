using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace YiSha.Admin.WebApi.Controllers
{
    /// <summary>
    /// 二层左右侧测点清单：按系统从 Config/SysXml/{SYS}.xml 读取，
    /// 左侧用"探头表"（Device/Probe@name），右侧用"第二层右侧_状态对比数据数据_不要改动"（Device@name）。
    /// 不做缓存：每次请求现读现解析（文件只有几十KB，开销可忽略），
    /// 更新 XML 后保存即生效，无需重启 WebApi；任一系统缺 XML 文件时返回 null
    /// （调用方保持不过滤的现状并记日志）。
    /// 返回按 XML 文档顺序编号的字典，页面显示顺序与 XML 顺序一致。
    /// </summary>
    internal static class SysXmlPointList
    {
        /// <summary>清单类型：左侧探头表 / 右侧状态对比</summary>
        internal enum Kind
        {
            Probe,
            RightCompare
        }

        private const string ProbeTypeName = "探头表";
        private const string RightCompareTypeName = "第二层右侧_状态对比数据数据_不要改动";

        /// <summary>
        /// XML 目录：优先取配置 SystemConfig:SysXmlDir（现场如 D:\HYH_3D\19_HongYanHe_Data\StreamingAssets），
        /// 未配置时默认 WebApi 运行目录下 Config\SysXml。按 {SYS}.xml 精确文件名读取，不枚举目录，
        /// 目录里放其他文件不会被误读。
        /// </summary>
        private static string ResolveXmlDir()
        {
            var dir = YiSha.Util.GlobalContext.SystemConfig?.SysXmlDir;
            return string.IsNullOrWhiteSpace(dir)
                ? Path.Combine(AppContext.BaseDirectory, "Config", "SysXml")
                : dir;
        }

        /// <summary>
        /// 取 PointName（可为逗号分隔的多个系统）对应的测点清单：key=点名，value=在 XML 中的顺序号
        /// （多系统时按参数里系统的先后顺序连续编号，先出现的系统排在前面）。
        /// 返回 null 表示至少一个系统没有对应 XML 文件或解析失败，调用方应保持不过滤的现状。
        /// </summary>
        internal static Dictionary<string, int> TryGetOrderMap(string pointName, Kind kind, ILogger logger)
        {
            if (string.IsNullOrWhiteSpace(pointName)) return null;

            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in pointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string sys = raw.Trim();
                if (sys.Length == 0) continue;

                List<string> names = LoadList(sys, kind, logger);
                if (names == null)
                {
                    // 缺文件/解析失败：保持现状不过滤（记日志由 LoadList 完成），整体返回 null
                    return null;
                }
                foreach (string name in names)
                {
                    if (!map.ContainsKey(name))
                    {
                        map.Add(name, map.Count);
                    }
                }
            }
            return map.Count > 0 ? map : null;
        }

        /// <summary>
        /// 测点编码在清单中的顺序号；不在清单内返回 -1。序列设备段带机组号前缀（如 5ADG511MT），
        /// 统一去掉开头数字后再与清单（ADG511MT）比较。过滤和排序共用一个序号，
        /// 保证显示顺序与 XML 顺序一致。
        /// </summary>
        internal static int OrderOf(Dictionary<string, int> map, string deviceCode)
        {
            if (map == null || string.IsNullOrEmpty(deviceCode)) return -1;
            if (map.TryGetValue(deviceCode, out int idx)) return idx;
            var normalized = deviceCode.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            return normalized.Length > 0 && map.TryGetValue(normalized, out idx) ? idx : -1;
        }

        /// <summary>
        /// 读取并解析 {SYS}.xml，返回按文档顺序排列、去重后的点名列表；
        /// 文件缺失或解析失败返回 null（调用方不过滤）；找到 Type 但无测点返回空列表（按空清单处理）。
        /// </summary>
        private static List<string> LoadList(string sys, Kind kind, ILogger logger)
        {
            string path = Path.Combine(ResolveXmlDir(), sys + ".xml");
            if (!File.Exists(path))
            {
                logger?.LogWarning("SysXmlPointList: 未找到系统 {SYS} 的 XML 清单 {Path}，本次请求保持不过滤", sys, path);
                return null;
            }

            try
            {
                var doc = XDocument.Load(path);
                string typeName = kind == Kind.Probe ? ProbeTypeName : RightCompareTypeName;
                var typeEl = doc.Root?.Elements("Type")
                    .FirstOrDefault(t => string.Equals((string)t.Attribute("name"), typeName, StringComparison.Ordinal));
                if (typeEl == null)
                {
                    logger?.LogWarning("SysXmlPointList: {Path} 中未找到 Type[{TypeName}]，该系统按空清单处理", path, typeName);
                    return new List<string>();
                }

                // 探头表：Device/Probe@name（中间隔 DeviceType 层）；右侧：Device@name（直接挂在 Type 下）
                string elementName = kind == Kind.Probe ? "Probe" : "Device";
                var names = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var el in typeEl.Descendants(elementName))
                {
                    string name = ((string)el.Attribute("name"))?.Trim();
                    if (!string.IsNullOrEmpty(name) && seen.Add(name))
                    {
                        names.Add(name);
                    }
                }
                return names;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "SysXmlPointList: 解析 {Path} 失败，本次请求保持不过滤", path);
                return null;
            }
        }
    }
}
