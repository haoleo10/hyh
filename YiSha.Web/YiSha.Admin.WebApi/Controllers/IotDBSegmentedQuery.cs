using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YiSha.Model.IotDBData;

namespace YiSha.Admin.WebApi.Controllers
{
    /// <summary>
    /// IoTDB 历史区间查询的分段拉取（游标续查）。
    /// 服务端单查询硬上限 50000 行（超过报 code 708），单段带 limit 50000 查询；
    /// 返回行数等于 limit 视为被截断，以本段最后一个时间戳 +1ms 为下一段起点继续查，
    /// 直到返回行数小于 limit 为止，全部段合并后返回，保证大时间段数据不丢。
    /// </summary>
    internal static class IotDBSegmentedQuery
    {
        // 服务端单查询硬上限 50000 行（超过报 code 708），分段 limit 取 50000
        private const int SegmentLimit = 50000;

        /// <summary>
        /// 分段查询 [start, end) 区间（首段保持原有边界语义 time > start and time &lt; end）。
        /// 查询失败抛 HttpRequestException，由调用方按原有方式处理。
        /// </summary>
        /// <param name="client">已配置好请求头的 HttpClient</param>
        /// <param name="url">IoTDB REST 地址</param>
        /// <param name="paths">FROM 后的路径串（可逗号分隔多个）</param>
        /// <param name="start">开始时间（不含）</param>
        /// <param name="end">结束时间（不含）</param>
        /// <param name="ct">取消令牌</param>
        public static async Task<IotDBinfoLow> QueryAsync(HttpClient client, string url, string paths, DateTime start, DateTime end, CancellationToken ct = default)
        {
            IotDBinfoLow merged = null;
            long? continueFromMs = null;

            while (true)
            {
                string json = BuildSql(paths, start, end, continueFromMs);
                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage response = await client.PostAsync(url, content, ct);
                    response.EnsureSuccessStatusCode();
                    string body = await response.Content.ReadAsStringAsync(ct);
                    if (string.IsNullOrEmpty(body)) break;

                    IotDBinfoLow seg = JsonConvert.DeserializeObject<IotDBinfoLow>(body);
                    if (seg == null || seg.timestamps == null || seg.timestamps.Count == 0)
                    {
                        // 空段：首查为空时把空结果返回（保持调用方判空行为），续查为空说明已查完
                        if (merged == null) merged = seg;
                        break;
                    }

                    merged = Merge(merged, seg);
                    if (seg.timestamps.Count < SegmentLimit) break;

                    // 被截断：从本段最后一个时间戳的下一毫秒继续（毫秒精度，+1ms 不重不漏）
                    continueFromMs = seg.timestamps[seg.timestamps.Count - 1] + 1;
                }
            }
            return merged;
        }

        private static string BuildSql(string paths, DateTime start, DateTime end, long? continueFromMs)
        {
            // 续查段起点用毫秒时间戳字面量（epoch ms），避免时区解析歧义
            string lower = continueFromMs.HasValue
                ? "time >= " + continueFromMs.Value
                : "time > " + start.ToString("yyyy-MM-dd HH:mm:ss");
            return "{\"sql\":\"SELECT * FROM " + paths + " where " + lower
                + " and time < " + end.ToString("yyyy-MM-dd HH:mm:ss")
                + " limit " + SegmentLimit + "\" }";
        }

        private static IotDBinfoLow Merge(IotDBinfoLow acc, IotDBinfoLow seg)
        {
            if (acc == null) return seg;
            // 同一 SQL 各段列序一致，expressions 取首段，timestamps/values 逐段拼接
            if (acc.timestamps == null) acc.timestamps = new List<long>();
            acc.timestamps.AddRange(seg.timestamps);
            if (acc.values == null || seg.values == null) return acc;
            for (int i = 0; i < acc.values.Count && i < seg.values.Count; i++)
            {
                acc.values[i].AddRange(seg.values[i]);
            }
            return acc;
        }
    }
}
