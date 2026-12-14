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
    /// IoTDB 历史区间查询的分段拉取。
    /// 服务端对单查询数据集行数有硬上限 50000 行（超过报 code 708，limit 无法规避），
    /// 因此按时间段分段：初始段长 1 天，某段报 708 则段长减半重试，
    /// 数据稀疏的段（&lt;10000 行）之后段长加倍以减少请求次数；
    /// 各段合并后返回，保证大时间段数据不丢。
    /// </summary>
    internal static class IotDBSegmentedQuery
    {
        private const int SegmentLimit = 50000;

        private static readonly TimeSpan InitialSegment = TimeSpan.FromDays(1);
        private static readonly TimeSpan MinSegment = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaxSegment = TimeSpan.FromDays(30);

        /// <summary>
        /// 分段查询 (start, end) 区间（首段保持原有边界语义 time > start，后续段 time >= 段起点，不重不漏）。
        /// 查询失败抛 HttpRequestException，由调用方按原有方式处理。
        /// </summary>
        /// <param name="client">已配置好请求头的 HttpClient</param>
        /// <param name="url">IoTDB REST 地址</param>
        /// <param name="paths">FROM 后的路径串（可逗号分隔多个）</param>
        /// <param name="start">开始时间（首段不含）</param>
        /// <param name="end">结束时间（不含）</param>
        /// <param name="ct">取消令牌</param>
        public static async Task<IotDBinfoLow> QueryAsync(HttpClient client, string url, string paths, DateTime start, DateTime end, CancellationToken ct = default)
        {
            IotDBinfoLow merged = null;
            DateTime segStart = start;
            TimeSpan segLen = InitialSegment;
            bool exclusiveStart = true;

            while (segStart < end)
            {
                DateTime segEnd = segStart + segLen;
                if (segEnd > end) segEnd = end;

                string json = BuildSql(paths, segStart, segEnd, exclusiveStart);
                string body;
                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage response = await client.PostAsync(url, content, ct);
                    response.EnsureSuccessStatusCode();
                    body = await response.Content.ReadAsStringAsync(ct);
                }
                if (string.IsNullOrEmpty(body)) break;

                // IoTDB 错误体：708=数据集超单查询上限，段长减半重试；其他错误直接抛出
                if (body.Contains("\"code\":708"))
                {
                    if (segLen <= MinSegment)
                        throw new HttpRequestException("IoTDB 单秒数据量超过 50000 行，无法分段查询: " + body);
                    segLen = TimeSpan.FromTicks(Math.Max(segLen.Ticks / 2, MinSegment.Ticks));
                    continue;
                }
                if (body.Contains("\"code\":"))
                    throw new HttpRequestException("IoTDB 查询失败: " + body);

                IotDBinfoLow seg = JsonConvert.DeserializeObject<IotDBinfoLow>(body);
                // 段成功后，后续段起点改为含边界（上一段 time < 段终点不含，正好衔接）
                exclusiveStart = false;
                merged = Merge(merged, seg);

                int rows = seg?.timestamps?.Count ?? 0;
                segStart = segEnd;

                // 自适应段长：接近上限减半（防御），稀疏则加倍减少请求次数
                if (rows >= SegmentLimit * 9 / 10)
                    segLen = TimeSpan.FromTicks(Math.Max(segLen.Ticks / 2, MinSegment.Ticks));
                else if (rows < 10000 && segLen < MaxSegment)
                    segLen = TimeSpan.FromTicks(Math.Min(segLen.Ticks * 2, MaxSegment.Ticks));
            }
            return merged;
        }

        private static string BuildSql(string paths, DateTime segStart, DateTime segEnd, bool exclusiveStart)
        {
            string lower = (exclusiveStart ? "time > " : "time >= ") + segStart.ToString("yyyy-MM-dd HH:mm:ss");
            return "{\"sql\":\"SELECT * FROM " + paths + " where " + lower
                + " and time < " + segEnd.ToString("yyyy-MM-dd HH:mm:ss")
                + " limit " + SegmentLimit + "\" }";
        }

        private static IotDBinfoLow Merge(IotDBinfoLow acc, IotDBinfoLow seg)
        {
            if (seg == null || seg.timestamps == null || seg.timestamps.Count == 0) return acc;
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
