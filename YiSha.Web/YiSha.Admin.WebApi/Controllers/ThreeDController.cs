using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using NPOI.POIFS.Crypt.Dsig;
using NPOI.SS.Formula.Functions;
using Quartz;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YiSha.Entity.SystemManage;
using YiSha.Entity.ThreeDimensionsManage;
using YiSha.Model.IotDBData;
using YiSha.Service.SystemManage;
using YiSha.Service.ThreeDimensionsManage;
using YiSha.Util;
using YiSha.Util.Model;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace YiSha.Admin.WebApi.Controllers
{

    /// <summary>
    /// 三维接口
    /// </summary>
    [Route("[controller]/[action]")]
    [ApiController]
    [AuthorizeFilter]
    public class ThreeDController : ControllerBase
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<ThreeDController> _logger;


        public ThreeDController(IHttpClientFactory httpClientFactory, ILogger<ThreeDController> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        /// <summary>
        /// 二层左边数据列表 NEW
        /// </summary>
        /// <param name="SystemName"></param>
        /// <param name="DataType"></param>
        /// <param name="StartTime"></param>
        /// <param name="EndTime"></param>
        /// <param name="Model"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> GetIOTDBThreeKNSAnd3K(
        [FromQuery] string SystemName,
        [FromQuery] string DataType,
        [FromQuery] string StartTime,
        [FromQuery] string EndTime,
        [FromQuery] string Model)
        {
            try
            {
                // 1. 参数校验
                if (string.IsNullOrWhiteSpace(SystemName))
                    return new List<DeviceMatchResult>(); // 或抛出验证异常

                // 2. 构建查询（避免字符串拼接注入，此处仅为示例）
                var json = BuildJsonQuery(SystemName, DataType, StartTime, EndTime);

                // 3. 获取 HttpClient
                var client = _httpClientFactory.CreateClient("IotDBClient");

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var url = GlobalContext.SystemConfig.IotDBURL;

                // 4. 发送请求（使用 CancellationToken 支持超时）
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(
                    CancellationToken.None,
                    HttpContext?.RequestAborted ?? CancellationToken.None);
                cts.CancelAfter(TimeSpan.FromSeconds(30)); // 双重超时保护

                var response = await client.PostAsync(url, content, cts.Token);
                response.EnsureSuccessStatusCode();

                var responseBody = await response.Content.ReadAsStringAsync(cts.Token);

                if (string.IsNullOrEmpty(responseBody))
                    return new List<DeviceMatchResult>();

                var jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
                if (jsonData == null)
                    return new List<DeviceMatchResult>();

                // 5. 匹配逻辑
                if (Model == "M" && DataType == "0")
                {
                    return Model == "M"
                   ? MatchFssAndReactor(jsonData, 'M')
                   : MatchFssAndReactor(jsonData, 'S');

                }
                else
                {
                    return Model == "M"
                   ? MatchFssAndReactor(jsonData, 'M', true)
                   : MatchFssAndReactor(jsonData, 'S', true);

                }

            }
            catch (OperationCanceledException) when (HttpContext?.RequestAborted.IsCancellationRequested == true)
            {
                _logger.LogWarning("请求被客户端取消，SystemName: {SystemName}", SystemName);
                return new List<DeviceMatchResult>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "查询 IoTDB 失败，SystemName: {SystemName}", SystemName);
                return new List<DeviceMatchResult>();  // 返回空集合，避免调用方 NullReference
            }
        }

        private string BuildJsonQuery(string systemName, string dataType, string startTime, string endTime)
        {
            if (dataType == "0")
            {
                return $"{{\"sql\":\"select last* value from root.KNS.AA5.*{systemName}*,root.FSS.AA5.*{systemName}*\" }}";
            }
            else
            {
                // 时间参数需要加引号（IoTDB SQL 要求字符串常量用单引号）
                var start = DateTime.TryParse(startTime, out var s) ? s.ToString("yyyy-MM-dd HH:mm:ss") : "1970-01-01 00:00:00";
                var end = DateTime.TryParse(endTime, out var e) ? e.ToString("yyyy-MM-dd HH:mm:ss") : "2038-01-01 00:00:00";
                return $"{{\"sql\":\"select * from root.KNS.AA5.*{systemName}*,root.FSS.AA5.*{systemName}* where time = {start} limit 50000\" }}";
            }
        }


        /// <summary>
        /// 二层左边数据列表
        /// </summary>
        /// <param name="SystemName">系统名字</param>
        /// <param name="DataType">数据类型（0 实时 1历史）</param>
        /// <param name="StartTime">开始时间</param>
        /// <param name="EndTime">结束时间</param>
        /// <returns></returns>
        /// <summary>
        /// 向 IoTDB 发送一次查询并反序列化结果，失败返回 null（保持原有吞错行为）
        /// </summary>
        private static async Task<IotDBinfoLow> QueryIotDB(string json, string url)
        {
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException)
                {
                    return null;
                }
            }
            return JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
        }

        /// <summary>
        /// 二层左边数据列表
        /// </summary>
        /// <param name="SystemName">系统名字</param>
        /// <param name="DataType">数据类型（0 实时 1历史）</param>
        /// <param name="StartTime">开始时间</param>
        /// <param name="EndTime">结束时间</param>
        /// <param name="StartTimeKNS">KNS开始时间（可选，不传则用StartTime）</param>
        /// <param name="EndTimeKNS">KNS结束时间（可选，不传则用EndTime）</param>
        /// <param name="StartTime3K">3K开始时间（可选，不传则用StartTime）</param>
        /// <param name="EndTime3K">3K结束时间（可选，不传则用EndTime）</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> GetIOTDBThreeKNSAnd3K1([FromQuery] string SystemName, [FromQuery] string DataType, [FromQuery] string StartTime, [FromQuery] string EndTime, [FromQuery] string Model,
            [FromQuery] string StartTimeKNS, [FromQuery] string EndTimeKNS, [FromQuery] string StartTime3K, [FromQuery] string EndTime3K)
        {
            // KNS/3K 分时间段支持：未传分时段时间时回退到统一 StartTime/EndTime，旧调用方式兼容
            if (string.IsNullOrWhiteSpace(StartTimeKNS)) StartTimeKNS = StartTime;
            if (string.IsNullOrWhiteSpace(EndTimeKNS)) EndTimeKNS = EndTime;
            if (string.IsNullOrWhiteSpace(StartTime3K)) StartTime3K = StartTime;
            if (string.IsNullOrWhiteSpace(EndTime3K)) EndTime3K = EndTime;

            var url = GlobalContext.SystemConfig.IotDBURL;
            IotDBinfoLow jsonData;

            if (DataType == "1")
            {
                // 历史模式：KNS、3K 各用各的时间分两次查询，合并后再配对
                string jsonKns = "{\"sql\":\"select * value from root.KNS.AA5.*" + SystemName + "* where time=" + DateTime.Parse(StartTimeKNS).ToString("yyyy-MM-dd HH:mm:ss") + " limit 50000\" }";
                string json3k = "{\"sql\":\"select * value from root.FSS.AA5.*" + SystemName + "* where time=" + DateTime.Parse(StartTime3K).ToString("yyyy-MM-dd HH:mm:ss") + " limit 50000\" }";
                IotDBinfoLow knsData = await QueryIotDB(jsonKns, url);
                IotDBinfoLow fssData = await QueryIotDB(json3k, url);
                jsonData = MergeIotDBResults(knsData, fssData);
            }
            else
            {
                string json = "{\"sql\":\"select last* value from root.KNS.AA5.*" + SystemName + "*,root.FSS.AA5.*" + SystemName + "*\" }";
                jsonData = await QueryIotDB(json, url);
            }

            if (jsonData != null)
            {
                // includeSingleSide：任一侧该时刻无数据时该侧置 null，测点保留显示
                // M/S 过滤已废弃：测点范围以 Config/SysXml/{SYS}.xml 的"探头表"清单为准，显示顺序与 XML 一致
                List<DeviceMatchResult> deviceMatchResults = DataType == "1"
                    ? MatchFssAndReactor(jsonData, ' ', true, true)
                    : MatchFssAndReactor(jsonData, ' ', false, true);

                // 过滤并按 XML 顺序排序：OrderOf 返回测点在清单中的顺序号，-1 表示不在清单内
                var probeOrder = SysXmlPointList.TryGetOrderMap(SystemName, SysXmlPointList.Kind.Probe, _logger);
                if (probeOrder != null && deviceMatchResults != null)
                {
                    deviceMatchResults = deviceMatchResults
                        .Select(r => new { Result = r, Order = SysXmlPointList.OrderOf(probeOrder, r.DeviceCode) })
                        .Where(x => x.Order >= 0)
                        .OrderBy(x => x.Order)
                        .Select(x => x.Result)
                        .ToList();
                }
                return deviceMatchResults;
            }
            return null;
        }


        // 配对结果
        public class DeviceMatchResult
        {

            public DateTime? Timestamp { get; set; }
            /// <summary>
            /// 设备编号 5ABP020SN
            /// </summary>
            public string DeviceCode { get; set; }

            public string FSS_Path { get; set; }
            public string FSS_Value { get; set; }

            public string Reactor_Path { get; set; }
            public string Reactor_Value { get; set; }

            /// <summary>
            /// FSS(3K)侧数据的时间戳
            /// </summary>
            public string FSS_Time { get; set; }

            /// <summary>
            /// KNS(Reactor)侧数据的时间戳
            /// </summary>
            public string Reactor_Time { get; set; }

            public bool? IsAlert { get; set; }
            public int? WarningValue  { get; set; }

        }

        /// <summary>
        /// 合并两次 IoTDB 查询结果（KNS、3K 分开查时合并后再配对）；
        /// 仅适用于单次等值时间点查询（每次查询最多 1 个时间戳），
        /// 配对结果的时间戳取 KNS 侧时间
        /// </summary>
        private static IotDBinfoLow MergeIotDBResults(IotDBinfoLow a, IotDBinfoLow b)
        {
            if (a == null) return b;
            if (b == null) return a;
            IotDBinfoLow merged = new IotDBinfoLow
            {
                expressions = new List<string>(),
                timestamps = new List<long>(),
                values = new List<List<string>>()
            };
            // 某侧无数据时 values 可能是 0 个列表而 expressions 仍有列名，
            // 按 expressions 列数补齐空列表，否则合并后列数对不上、配对直接判空
            PadValues(a);
            PadValues(b);
            if (a.expressions != null) merged.expressions.AddRange(a.expressions);
            if (b.expressions != null) merged.expressions.AddRange(b.expressions);
            if (a.timestamps != null) merged.timestamps.AddRange(a.timestamps);
            if (b.timestamps != null) merged.timestamps.AddRange(b.timestamps);
            if (a.values != null) merged.values.AddRange(a.values);
            if (b.values != null) merged.values.AddRange(b.values);
            return merged;
        }

        /// <summary>
        /// 把 values 补齐到与 expressions 列数一致（缺的列补空列表，表示该列无数据）
        /// </summary>
        private static void PadValues(IotDBinfoLow d)
        {
            int cols = d.expressions?.Count ?? 0;
            if (d.values == null) d.values = new List<List<string>>();
            while (d.values.Count < cols) d.values.Add(new List<string>());
        }

        public static List<DeviceMatchResult> MatchFssAndReactor(IotDBinfoLow data, char Model, bool ishistory = false, bool includeSingleSide = false)
        {
            var result = new List<DeviceMatchResult>();

            if (ishistory)
            {

                var paths = data.expressions;          // List<string>
                var values = data.values;              // List<List<object>> 或 List<List<string>>
                var timestamps = data.timestamps;      // List<long> 毫秒级 Unix 时间戳

                if (paths == null || values == null || timestamps == null)
                    return null;

                if (paths.Count != values.Count)
                    return null;

                int timeCount = timestamps.Count;
                for (int t = 0; t < timeCount; t++)
                {
                    var fssDic = new Dictionary<string, (string path, double value)>();
                    var reactorDic = new Dictionary<string, (string path, double value)>();

                    for (int i = 0; i < paths.Count; i++)
                    {
                        var path = paths[i];
                        var valueList = values[i];

                        if (valueList == null || valueList.Count <= t)
                            continue;

                        var raw = valueList[t]?.ToString();
                        if (string.IsNullOrEmpty(raw))
                            ;

                        if (!double.TryParse(raw,
                                             System.Globalization.NumberStyles.Any,
                                             System.Globalization.CultureInfo.InvariantCulture,
                                             out double parsedValue))
                            ;

                        var code = ExtractDeviceCode(path);
                        if (string.IsNullOrEmpty(code))
                            ;

                        if (path.StartsWith("root.FSS", StringComparison.OrdinalIgnoreCase))
                            fssDic[code] = (path, parsedValue);
                        else if (path.StartsWith("root.KNS", StringComparison.OrdinalIgnoreCase))
                            reactorDic[code] = (path, parsedValue);
                    }

                    foreach (var code in reactorDic.Keys)
                    {
                        if (reactorDic.TryGetValue(code, out var reactorInfo))
                        {
                            if (!char.IsWhiteSpace(Model))
                            {
                                if (code.Length < 2 || char.ToUpper(code[^2]) != Model)
                                    continue;
                            }

                            // ★ 将 long 时间戳转换为 DateTime（这里使用 UTC 时间，可根据需求调整）
                            DateTime timestampDateTime = DateTimeOffset.FromUnixTimeMilliseconds(timestamps[t]).UtcDateTime;
                            // 两侧数据共用该行的时间戳（历史查询按同一时间点对齐）
                            string rowTime = DateTimeOffset.FromUnixTimeMilliseconds(timestamps[t]).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

                            bool hasFss = fssDic.TryGetValue(code, out var fssInfo);
                            if (!hasFss && !includeSingleSide) continue;   // 缺 FSS 侧：默认整条丢弃（原行为）

                            result.Add(new DeviceMatchResult
                            {
                                Timestamp = timestampDateTime,        // 现在为 DateTime 类型
                                DeviceCode = code,
                                FSS_Path = hasFss ? fssInfo.path : null,
                                FSS_Value = hasFss ? fssInfo.value.ToString("F3") : null,
                                FSS_Time = hasFss ? rowTime : null,
                                Reactor_Path = reactorInfo.path,
                                Reactor_Value = reactorInfo.value.ToString("F3"),
                                Reactor_Time = rowTime
                            });
                        }
                    }

                    // 只有 FSS 单边数据：KNS 侧置 null
                    if (includeSingleSide)
                    {
                        foreach (var code in fssDic.Keys)
                        {
                            if (reactorDic.ContainsKey(code)) continue;
                            if (!char.IsWhiteSpace(Model))
                            {
                                if (code.Length < 2 || char.ToUpper(code[^2]) != Model)
                                    continue;
                            }
                            DateTime timestampDateTime = DateTimeOffset.FromUnixTimeMilliseconds(timestamps[t]).UtcDateTime;
                            string rowTime = DateTimeOffset.FromUnixTimeMilliseconds(timestamps[t]).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                            var fssInfo = fssDic[code];
                            result.Add(new DeviceMatchResult
                            {
                                Timestamp = timestampDateTime,
                                DeviceCode = code,
                                FSS_Path = fssInfo.path,
                                FSS_Value = fssInfo.value.ToString("F3"),
                                FSS_Time = rowTime,
                                Reactor_Path = null,
                                Reactor_Value = null,
                                Reactor_Time = null
                            });
                        }
                    }
                }

            }
            else
            {
                // 取出路径、数值
                var paths = data.values[0];
                var values = data.values[1];

                // 字典：key=设备编号，value=(路径,值,该列数据时间戳)
                var fssDic = new Dictionary<string, (string path, string value, string time)>();
                var reactorDic = new Dictionary<string, (string path, string value, string time)>();

                for (int i = 0; i < paths.Count; i++)
                {
                    var path = paths[i];
                    var value = values[i];
                    var code = ExtractDeviceCode(path);
                    string columnTime = GetColumnTime(data, i);

                    if (string.IsNullOrEmpty(code)) continue;

                    // 分类存入 FSS / Reactor
                    if (path.StartsWith("root.FSS"))
                    {
                        fssDic[code] = (path, value, columnTime);
                    }
                    else if (path.StartsWith("root.KNS"))
                    {
                        reactorDic[code] = (path, value, columnTime);
                    }
                }

                // 配对：相同编号必须同时存在 FSS 和 Reactor
                foreach (var code in fssDic.Keys)
                {
                    if (reactorDic.TryGetValue(code, out var reactorInfo))
                    {
                        if (!char.IsWhiteSpace(Model))
                        {
                            if (code.Length < 2 || char.ToUpper(code[^2]) != Model)
                                continue;

                        }
                        result.Add(new DeviceMatchResult
                        {
                            DeviceCode = code,
                            FSS_Path = fssDic[code].path,
                            FSS_Value = double.Parse(fssDic[code].value).ToString("F3"),
                            FSS_Time = fssDic[code].time,
                            Reactor_Path = reactorInfo.path,
                            Reactor_Value = double.Parse(reactorInfo.value).ToString("F3"),
                            Reactor_Time = reactorInfo.time
                        });
                    }
                    else if (includeSingleSide)
                    {
                        // 只有 FSS 单边数据：KNS 侧置 null
                        if (!char.IsWhiteSpace(Model))
                        {
                            if (code.Length < 2 || char.ToUpper(code[^2]) != Model)
                                continue;
                        }
                        result.Add(new DeviceMatchResult
                        {
                            DeviceCode = code,
                            FSS_Path = fssDic[code].path,
                            FSS_Value = double.Parse(fssDic[code].value).ToString("F3"),
                            FSS_Time = fssDic[code].time,
                            Reactor_Path = null,
                            Reactor_Value = null
                        });
                    }
                }

                if (includeSingleSide)
                {
                    // 只有 KNS 单边数据：FSS 侧置 null
                    foreach (var code in reactorDic.Keys)
                    {
                        if (fssDic.ContainsKey(code)) continue;
                        if (!char.IsWhiteSpace(Model))
                        {
                            if (code.Length < 2 || char.ToUpper(code[^2]) != Model)
                                continue;
                        }
                        result.Add(new DeviceMatchResult
                        {
                            DeviceCode = code,
                            FSS_Path = null,
                            FSS_Value = null,
                            Reactor_Path = reactorDic[code].path,
                            Reactor_Value = double.Parse(reactorDic[code].value).ToString("F3"),
                            Reactor_Time = reactorDic[code].time
                        });
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 取 last* 查询结果中第 index 列的时间戳（毫秒），格式化为本地时间字符串；取不到返回 null
        /// </summary>
        private static string GetColumnTime(IotDBinfoLow data, int index)
        {
            if (data == null) return null;
            // last* 查询：timestamps 与各列并行
            if (data.timestamps != null && data.timestamps.Count > index && data.timestamps[index] > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(data.timestamps[index]).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }
            // 兜底：values 第 3 行为时间戳的返回格式
            if (data.values != null && data.values.Count >= 3 && index < (data.values[2]?.Count ?? 0)
                && long.TryParse(data.values[2][index], out long ms) && ms > 0)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }
            return null;
        }

        /// <summary>
        /// 从路径中提取设备编号：5ABP020SN
        /// </summary>
        private static string ExtractDeviceCode(string path)
        {
            try
            {
                // 切割路径，取倒数第二段作为测点编码（root.KNS.AA5.5GSS003VL_KCM_MON.value → 5GSS003VL_KCM_MON）。
                // 不能按下划线截断：下划线是测点名的一部分（如 5GSS003VL_KCM_MON），
                // 截断后页面只显示下划线后面的内容，且后缀相同的不同测点会编码撞车互相覆盖。
                // XML 清单侧匹配由 SysXmlPointList.OrderOf 去掉开头机组号数字后比较（5GSS003VL_KCM_MON ↔ GSS003VL_KCM_MON）
                return path.Split('.').Reverse().Skip(1).First();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// KNS原始数据
        /// </summary>
        /// <param name="SystemName">系统名</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfo> GetIOTDBThreeKNSSyetem([FromQuery] string SystemName)
        {
            TData<IotDBinfo> obj = new TData<IotDBinfo>();
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                var json = "{\"prefix_paths\":[\"root\",\"KNS\",\"AA5\",\"*" + SystemName + "*\"]}";

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(GlobalContext.SystemConfig.IotDBURLNew, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    obj.Message = e.Message;
                }
            }
            IotDBinfo data = JsonConvert.DeserializeObject<IotDBinfo>(responseBody);
            return data;
        }

        /// <summary>
        /// 3k
        /// </summary>
        /// <param name="SystemName">系统名</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfo> GetIOTDBThreeSyetem([FromQuery] string SystemName)
        {
            TData<IotDBinfo> obj = new TData<IotDBinfo>();
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                // var json = "{\"prefix_paths\":[\"root\",\"KNS\",\"AA5\",\"*" + SystemName + "*\"]}";
                var json = "{\"prefix_paths\":[\"root\",\"FSS\",\"AA5\",\"*" + SystemName + "*\"]}";

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(GlobalContext.SystemConfig.IotDBURLNew, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    obj.Message = e.Message;
                }
            }
            IotDBinfo data = JsonConvert.DeserializeObject<IotDBinfo>(responseBody);
            return data;
        }


        /// <summary>
        /// 数据清洗后传到iotdb
        /// </summary>
        /// <param name="SystemName">系统名</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfo> GetIOTDBThreeQXSyetem([FromQuery] string SystemName)
        {
            TData<IotDBinfo> obj = new TData<IotDBinfo>();
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                // var json = "{\"prefix_paths\":[\"root\",\"KNS\",\"AA5\",\"*" + SystemName + "*\"]}";
                var json = "{\"prefix_paths\":[\"root\",\"DATACL\",\"*" + SystemName + "*\"]}";


                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(GlobalContext.SystemConfig.IotDBURLNew, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    obj.Message = e.Message;
                }
            }
            IotDBinfo data = JsonConvert.DeserializeObject<IotDBinfo>(responseBody);
            return data;
        }

        /// <summary>
        /// EBsilon
        /// </summary>
        /// <param name="SystemName">系统名</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfo> GetIOTDBThreeEBSyetem([FromQuery] string SystemName)
        {
            TData<IotDBinfo> obj = new TData<IotDBinfo>();
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");

                // var json = "{\"prefix_paths\":[\"root\",\"KNS\",\"AA5\",\"*" + SystemName + "*\"]}";
                var json = "{\"prefix_paths\":[\"root\",\"Ebsilon\",\"AA5\",\"*" + SystemName + "*\"]}";
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(GlobalContext.SystemConfig.IotDBURLNew, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    obj.Message = e.Message;
                }
            }
            IotDBinfo data = JsonConvert.DeserializeObject<IotDBinfo>(responseBody);
            return data;
        }


        /// <summary>
        /// EBsilon 实时值，历史值接口
        /// </summary>
        /// <param name="PointName">点名</param>
        /// <param name="DataType">0;实时值,1：历史值</param>
        /// <param name="StartTime">开始时间</param>
        /// <param name="EndTime">结束时间</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfoLow> GetEbsilon([FromQuery] string PointName, [FromQuery] string DataType, [FromQuery] string StartTime, [FromQuery] string EndTime)
        {
            //接受返回数据字符串
            string responseBody = "";

            //接受错误信息
            string error = "";
            string[] letters = PointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string point = "";
            for (int i = 0; i < letters.Length; i++)
            {
                string letter = letters[i];
                point = point + "root.Ebsilon.AA5.*" + letter + "*";

                if (i != letters.Length - 1) point += ",";
            }

            using (HttpClient client = new HttpClient())
            {

                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var json = "";
                if (DataType == "0")
                {
                    json = "{\"sql\":\"select last* value from " + point + "\" }";

                }
                else
                {
                    json = "{\"sql\":\"select last* value from " + point + " where time >" + DateTime.Parse(StartTime).ToString("yyyy-MM-dd HH:mm:ss") + " and time< " + DateTime.Parse(EndTime).ToString("yyyy-MM-dd HH:mm:ss") + " limit 40000\" }";

                }
                var url = GlobalContext.SystemConfig.IotDBURL;

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {

                    error = e.Message;
                }
            }
            IotDBinfoLow jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            return jsonData;
        }




        /// <summary>
        /// 三维传到iotdb
        /// </summary>
        /// <param name="SystemName"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfo> GetIOTDBThreeDataSyetem([FromQuery] string SystemName)
        {
            TData<IotDBinfo> obj = new TData<IotDBinfo>();
            string responseBody = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                // var json = "{\"prefix_paths\":[\"root\",\"KNS\",\"AA5\",\"*" + SystemName + "*\"]}";
                var json = "{\"prefix_paths\":[\"root\",\"Vis\",\"*" + SystemName + "*\"]}";


                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(GlobalContext.SystemConfig.IotDBURLNew, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    obj.Message = e.Message;
                }
            }
            IotDBinfo data = JsonConvert.DeserializeObject<IotDBinfo>(responseBody);
            return data;
        }

        private ParamAlertsService paramAlertsService = new ParamAlertsService();

        /// <summary>
        /// 报警段状态（进程内存）：key = AlarmLayer|Source_SYS|Param_Key|DataType。
        /// 越限写入时占位，前端检测到回落时调 AlertRecover 清除；
        /// 占位期间同一测点的重复越限不再写入，实现"连续报警只记首次越限，
        /// 恢复后再次越限才重新记录"。
        /// 进程重启状态会丢失：浏览器端 triggeredSet 仍持有触发标记不会重复上报，
        /// 影响最多是重启后刷新页面时同一段报警多写一条，可接受。
        /// </summary>
        private static readonly ConcurrentDictionary<string, byte> AlarmEpisodeStates = new ConcurrentDictionary<string, byte>();

        private static string BuildEpisodeKey(string alarmLayer, string sourceSys, string paramKey, string dataType)
        {
            return alarmLayer + "|" + sourceSys + "|" + paramKey + "|" + dataType;
        }

        /// <summary>
        ///  报警自己添加接口
        /// </summary>
        /// <param name="Param_Key"></param>
        /// <param name="Param_Value1"></param>
        /// <param name="Param_Value2"></param>
        /// <param name="Source_SYS"></param>
        /// <param name="AlarmLayer"></param>
        /// <param name="Param_Value1_Time">值(3K)的数据时间戳（可选，与报警时间区分）</param>
        /// <param name="Param_Value2_Time">值(KNS)的数据时间戳（可选，与报警时间区分）</param>
        [HttpGet]
        public async Task AlertBJ([FromQuery] string Param_Key, [FromQuery] string Param_Value1, [FromQuery] string Param_Value2, [FromQuery] string Source_SYS, [FromQuery] string AlarmLayer ,[FromQuery] string DataType,
            [FromQuery] string Param_Value1_Time = null, [FromQuery] string Param_Value2_Time = null)
        {
            // 注意：此方法必须为 async Task 而非 async void，
            // async void 中逃逸的异常会直接崩溃 w3wp 进程，导致 IIS 应用池频繁停止
            try
            {
                // 两个值各自的数据时间戳：解析失败/未传则为 null，不影响原有写入流程
                DateTime? valueTime3K = DateTime.TryParse(Param_Value1_Time, out DateTime vt3k) ? vt3k : (DateTime?)null;
                DateTime? valueTimeKNS = DateTime.TryParse(Param_Value2_Time, out DateTime vtkns) ? vtkns : (DateTime?)null;

                // 触发报警写入预报警表（param_pre_alerts），人工确认后才进入报警列表
                PreAlertsService preAlertsService = new PreAlertsService();

                if (!int.TryParse(AlarmLayer, out int alarmLayer))
                {
                    _logger.LogError("AlertBJ 参数 AlarmLayer 无法解析: {AlarmLayer}, Param_Key: {Param_Key}", AlarmLayer, Param_Key);
                    return;
                }

                // 去重（2026-12-01 起改为报警段模式，替代"Status=0 未处理"判断）：
                // 同一测点的报警段未结束时（前端未发恢复信号）不再重复写入；
                // 前端回落时调 AlertRecover 清除占位，再次越限即可重新记录。
                // 这样"恢复后再次报警"即使上一条预报警还没人处理，也能正常写入。
                string episodeKey = BuildEpisodeKey(AlarmLayer, Source_SYS, Param_Key, DataType);
                if (!AlarmEpisodeStates.TryAdd(episodeKey, 1))
                {
                    return;
                }

                PreAlertsEntity entity = new PreAlertsEntity();
                entity.Name = "警报参数：" + Param_Key;
                entity.Param_Key = Param_Key;
                entity.Param_Value = Param_Value1;
                entity.Param_Value1 = Param_Value2;
                entity.Param_Value_Time = valueTime3K;
                entity.Param_Value1_Time = valueTimeKNS;

                entity.Source_SYS = Source_SYS;
                entity.AlarmLayer = alarmLayer;
                if (DataType == "1")
                {
                    entity.Remark = "快速演变";
                }
                await preAlertsService.SaveForm(entity);
            }
            catch (Exception ex)
            {
                // 吞掉异常并记录日志，绝不能让异常逃逸出此方法导致进程崩溃
                _logger.LogError(ex, "AlertBJ 处理失败, Param_Key: {Param_Key}, AlarmLayer: {AlarmLayer}", Param_Key, AlarmLayer);
            }
        }

        /// <summary>
        /// 报警恢复信号：前端检测到测点由越限回落到正常时调用，结束该测点的报警段，
        /// 之后再次越限才会重新写入预报警。幂等：重复调用/无对应报警段时直接忽略。
        /// </summary>
        /// <param name="Param_Key">点名</param>
        /// <param name="Source_SYS">所属系统</param>
        /// <param name="AlarmLayer">报警层级</param>
        /// <param name="DataType">数据类型（与 AlertBJ 保持一致）</param>
        [HttpGet]
        public void AlertRecover([FromQuery] string Param_Key, [FromQuery] string Source_SYS, [FromQuery] string AlarmLayer, [FromQuery] string DataType)
        {
            string episodeKey = BuildEpisodeKey(AlarmLayer, Source_SYS, Param_Key, DataType);
            AlarmEpisodeStates.TryRemove(episodeKey, out _);
        }

        /// <summary>
        /// 警报数
        /// </summary>
        /// <param name="AlarmLayer">层级</param>
        /// <param name="SYS">系统名</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<int> AlertBJNum(string AlarmLayer, string SYS)
        {
            List<ParamAlertsEntity> paramAlertsEntities = new List<ParamAlertsEntity>();
            paramAlertsEntities = await paramAlertsService.GetLists(AlarmLayer, SYS);
            int num = paramAlertsEntities.Count;
            return num;
        }


        /// <summary>
        /// 点名
        /// </summary>
        /// <param name="PointName"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> KNSAndFSSSinglePoint([FromQuery] string PointName)
        {
            //接受返回数据字符串
            string responseBody = "";

            //接受错误信息
            string error = "";
            using (HttpClient client = new HttpClient())
            {

                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var json = "";
                //定义query接口 查询前段语句 条件为空时 默认

                json = "{\"sql\":\"select last* value from root.KNS.AA5.*" + PointName + "*,root.FSS.AA5.*" + PointName + "*\" }";

                //定义query接口
                var url = GlobalContext.SystemConfig.IotDBURL;

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }

            IotDBinfoLow jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            if (jsonData != null)
            {
                List<DeviceMatchResult> deviceMatchResults = MatchFssAndReactor(jsonData, 'M');
                return deviceMatchResults;

            }
            else
            {
                return null;
            }

        }


        /// <summary>
        /// 状态对比分析（右边界面）NEW
        /// </summary>
        /// <param name="PointName">点名（用逗号分隔）</param>
        /// <param name="DataType">数据类型（0 实时数据 1历史数据）</param>
        /// <param name="StartTime">开始时间</param>
        /// <param name="EndTime">结束时间</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> RightView(
        [FromQuery] string PointName,
        [FromQuery] string DataType,
        [FromQuery] string StartTime,
        [FromQuery] string EndTime,
        [FromQuery] string StartTimeKNS,
        [FromQuery] string EndTimeKNS,
        [FromQuery] string StartTime3K,
        [FromQuery] string EndTime3K)
        {
            // 1. 参数校验
            if (string.IsNullOrWhiteSpace(PointName))
            {
                _logger.LogWarning("PointName 为空");
                return new List<DeviceMatchResult>();
            }

            // KNS/3K 分时间段支持：未传分时段时间时回退到统一 StartTime/EndTime，旧调用方式兼容
            if (string.IsNullOrWhiteSpace(StartTimeKNS)) StartTimeKNS = StartTime;
            if (string.IsNullOrWhiteSpace(EndTimeKNS)) EndTimeKNS = EndTime;
            if (string.IsNullOrWhiteSpace(StartTime3K)) StartTime3K = StartTime;
            if (string.IsNullOrWhiteSpace(EndTime3K)) EndTime3K = EndTime;

            try
            {
                // 2. 从工厂获取 HttpClient（不要 using 释放）
                var client = _httpClientFactory.CreateClient("IotDBClient");
                var url = GlobalContext.SystemConfig.IotDBURL;

                // 3. 支持取消令牌（前端关闭连接时自动中止）
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(
                    CancellationToken.None,
                    HttpContext?.RequestAborted ?? CancellationToken.None);
                cts.CancelAfter(TimeSpan.FromSeconds(30));   // 双重超时保护

                IotDBinfoLow jsonData;
                if (DataType == "1")
                {
                    // 历史模式：KNS、3K 各用各的时间分两次查询，合并后再配对
                    var knsPaths = BuildPointPathsByRoot(PointName, "root.KNS.AA5.*");
                    var fssPaths = BuildPointPathsByRoot(PointName, "root.FSS.AA5.*");
                    if (string.IsNullOrEmpty(knsPaths) && string.IsNullOrEmpty(fssPaths))
                        return new List<DeviceMatchResult>();
                    var knsData = await PostIotDBJson(client, url, BuildQueryJson(knsPaths, DataType, StartTimeKNS, EndTimeKNS), cts.Token);
                    var fssData = await PostIotDBJson(client, url, BuildQueryJson(fssPaths, DataType, StartTime3K, EndTime3K), cts.Token);
                    jsonData = MergeIotDBResults(knsData, fssData);
                }
                else
                {
                    // 实时模式：KNS、FSS 一条 SQL 查最新值
                    var pointPaths = BuildPointPaths(PointName);
                    if (string.IsNullOrEmpty(pointPaths))
                        return new List<DeviceMatchResult>();
                    jsonData = await PostIotDBJson(client, url, BuildQueryJson(pointPaths, DataType, StartTime, EndTime), cts.Token);
                }

                if (jsonData == null)
                    return new List<DeviceMatchResult>();

                // 7. 匹配逻辑（无 Model 参数，默认使用空格字符？根据原代码传入 ' '）
                // includeSingleSide：任一侧该时刻无数据时该侧置 null，测点保留显示
                var matches = DataType == "0"
                    ? MatchFssAndReactor(jsonData, ' ', false, true)
                    : MatchFssAndReactor(jsonData, ' ', true, true);

                // 7.1 测点范围以 Config/SysXml/{SYS}.xml 的"第二层右侧_状态对比数据数据_不要改动"清单为准，
                // 显示顺序与 XML 顺序一致；缺 XML 文件时返回 null，保持不过滤的现状
                var rightOrder = SysXmlPointList.TryGetOrderMap(PointName, SysXmlPointList.Kind.RightCompare, _logger);
                if (rightOrder != null && matches != null)
                {
                    matches = matches
                        .Select(m => new { Result = m, Order = SysXmlPointList.OrderOf(rightOrder, m.DeviceCode) })
                        .Where(x => x.Order >= 0)
                        .OrderBy(x => x.Order)
                        .Select(x => x.Result)
                        .ToList();
                }

                // 8. KNS 值为负数时置为 0 再参与后续对比
                if (matches != null)
                {
                    foreach (var item in matches)
                    {
                        if (double.TryParse(item.Reactor_Value,
                                            System.Globalization.NumberStyles.Any,
                                            System.Globalization.CultureInfo.InvariantCulture,
                                            out double knsValue) && knsValue < 0)
                        {
                            item.Reactor_Value = 0d.ToString("F3");
                        }
                    }
                }
                return matches ?? new List<DeviceMatchResult>();
            }
            catch (OperationCanceledException) when (HttpContext?.RequestAborted.IsCancellationRequested == true)
            {
                _logger.LogWarning("客户端取消请求，PointName: {PointName}", PointName);
                return new List<DeviceMatchResult>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "查询 IoTDB 失败，PointName: {PointName}", PointName);
                return new List<DeviceMatchResult>();   // 返回空集合，避免 NullReference
            }
        }

        // ---------- 辅助方法（可抽取到静态工具类） ----------

        /// <summary>
        /// 向 IoTDB 发送一次查询并反序列化结果，失败返回 null
        /// </summary>
        private static async Task<IotDBinfoLow> PostIotDBJson(HttpClient client, string url, string json, CancellationToken ct)
        {
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await client.PostAsync(url, content, ct);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrEmpty(body)) return null;
            return JsonConvert.DeserializeObject<IotDBinfoLow>(body);
        }

        /// <summary>
        /// 按指定 root 构建路径串（历史模式 KNS/3K 分开查询时使用）
        /// </summary>
        private string BuildPointPathsByRoot(string pointName, string rootPrefix)
        {
            var letters = pointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            if (letters.Length == 0) return string.Empty;

            var sb = new StringBuilder();
            int added = 0;
            foreach (var letter in letters)
            {
                var clean = Regex.Replace(letter.Trim(), @"[^a-zA-Z0-9_]", "");
                if (string.IsNullOrEmpty(clean)) continue;
                if (added > 0) sb.Append(',');
                sb.Append(rootPrefix).Append(clean).Append("*");
                added++;
            }
            return sb.ToString();
        }

        private string BuildPointPaths(string pointName)
        {
            var letters = pointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            if (letters.Length == 0) return string.Empty;

            // 使用 StringBuilder 提升性能
            var sb = new StringBuilder();
            for (int i = 0; i < letters.Length; i++)
            {
                // 对每个点进行简单清理（防止注入，仅允许字母数字下划线）
                var clean = Regex.Replace(letters[i].Trim(), @"[^a-zA-Z0-9_]", "");
                if (string.IsNullOrEmpty(clean)) continue;

                sb.Append("root.KNS.AA5.*")
                  .Append(clean).Append("*,")
                  .Append("root.FSS.AA5.*").Append(clean).Append("*");

                if (i != letters.Length - 1) sb.Append(',');
            }
            return sb.ToString();
        }

        private string BuildQueryJson(string pointPaths, string dataType, string startTime, string endTime)
        {
            if (dataType == "0")
            {
                return $"{{\"sql\":\"select last* value from {pointPaths}\" }}";
            }
            else
            {
                // 时间解析与格式化
                var start = DateTime.TryParse(startTime, out var s)
                    ? s.ToString("yyyy-MM-dd HH:mm:ss")
                    : "1970-01-01 00:00:00";
                var end = DateTime.TryParse(endTime, out var e)
                    ? e.ToString("yyyy-MM-dd HH:mm:ss")
                    : "2038-01-01 00:00:00";

                return $"{{\"sql\":\"select * from {pointPaths} where time = {start} limit 50000\" }}";
            }
        }







        /// <summary>
        /// 状态对比分析（右边界面）
        /// </summary>
        /// <param name="PointName">点名（用逗号分隔）</param>
        /// <param name="DataType">数据类型（0 实时数据 1历史数据）</param>
        /// <param name="StartTime">开始时间</param>
        /// <param name="EndTime">结束时间</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> RightView1([FromQuery] string PointName, [FromQuery] string DataType, [FromQuery] string StartTime, [FromQuery] string EndTime)
        {
            //接受返回数据字符串
            string responseBody = "";

            //接受错误信息
            string error = "";
            string[] letters = PointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string point = "";
            for (int i = 0; i < letters.Length; i++)
            {
                string letter = letters[i];
                point = point + "root.KNS.AA5.*" + letter + "*," + "root.FSS.AA5.*" + letter + "*";

                if (i != letters.Length - 1) point += ",";
            }

            using (HttpClient client = new HttpClient())
            {

                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var json = "";
                if (DataType == "0")
                {
                    json = "{\"sql\":\"select last* value from " + point + "\" }";

                }
                else
                {
                    json = "{\"sql\":\"select last* value from " + point + " where time >" + DateTime.Parse(StartTime).ToString("yyyy-MM-dd HH:mm:ss") + " and time< " + DateTime.Parse(EndTime).ToString("yyyy-MM-dd HH:mm:ss") + " limit 9000\" }";

                }
                var url = GlobalContext.SystemConfig.IotDBURL;

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {

                    error = e.Message;
                }
            }

            IotDBinfoLow jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            if (jsonData != null)
            {
                List<DeviceMatchResult> deviceMatchResults = MatchFssAndReactor(jsonData, ' ');
                return deviceMatchResults;
            }
            return null;
        }

        /// <summary>
        /// 登录日志
        /// </summary>
        /// <returns></returns>
        [HttpGet]
        public async Task<LogLoginEntity> sysloglogin()
        {

            LogLoginEntity logLoginEntity = new LogLoginEntity();
            LogLoginService logLoginService = new LogLoginService();
            logLoginEntity = await logLoginService.GetEntityNew();
            return logLoginEntity;
        }

        /// <summary>
        ///  三层右边View
        /// </summary>
        /// <param name="PointNameA"></param>
        /// <param name="PointNameB"></param>
        /// <param name="DataType"></param>
        /// <param name="StartTimeA"></param>
        /// <param name="StartTimeB"></param>
        /// <param name="StateA"></param>
        /// <param name="StateB"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> ThreeRightView([FromQuery] string PointNameA, [FromQuery] string PointNameB, [FromQuery] string DataType, [FromQuery] string StartTimeA, [FromQuery] string StartTimeB, [FromQuery] string StateA, [FromQuery] string StateB)
        {
            return await ThreeRightViewCore(PointNameA, PointNameB, DataType, StartTimeA, StartTimeB, StateA, StateB, 1);
        }

        /// <summary>
        ///  三层右边View（历史回放版）：参数与 ThreeRightView 相同，额外支持倍速和停止控制。
        ///  参数名 Multiple/Stop 与二/三层页面 URL 参数（url.json 集成模板）保持一致。
        /// </summary>
        /// <param name="PointNameA">A侧点名（逗号分隔）</param>
        /// <param name="PointNameB">B侧点名（逗号分隔）</param>
        /// <param name="DataType">数据类型（0 实时数据 1 历史数据）</param>
        /// <param name="StartTimeA">A侧查询时刻</param>
        /// <param name="StartTimeB">B侧查询时刻</param>
        /// <param name="StateA">A侧数据源（0=KNS，其他=FSS）</param>
        /// <param name="StateB">B侧数据源（0=KNS，其他=FSS）</param>
        /// <param name="Multiple">倍速（整数，默认1）。历史模式下查询窗口由 [t, t+1秒) 扩为 [t, t+Multiple秒)，仍取窗口内第一条数据；
        /// 调用方回放游标按 Multiple 秒步进即可实现倍速回放，窗口放宽后稀疏数据也不易查空。实时模式忽略该参数。</param>
        /// <param name="Stop">是否停止（"1"=停止）：停止时直接返回空列表，不查询 IoTDB</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> ThreeRightViewPlayback([FromQuery] string PointNameA, [FromQuery] string PointNameB, [FromQuery] string DataType, [FromQuery] string StartTimeA, [FromQuery] string StartTimeB, [FromQuery] string StateA, [FromQuery] string StateB, [FromQuery] string Multiple, [FromQuery] string Stop)
        {
            // 停止：不查 IoTDB，直接返回空
            if (Stop == "1")
            {
                return new List<DeviceMatchResult>();
            }

            // 倍速：默认 1，非法值按 1 处理
            int multiple = 1;
            if (!string.IsNullOrWhiteSpace(Multiple))
            {
                int.TryParse(Multiple, out multiple);
                if (multiple < 1) multiple = 1;
            }
            return await ThreeRightViewCore(PointNameA, PointNameB, DataType, StartTimeA, StartTimeB, StateA, StateB, multiple);
        }

        /// <summary>
        /// ThreeRightView 共用实现：multiple 为历史模式查询窗口秒数（原行为等价于 multiple=1）
        /// </summary>
        private async Task<List<DeviceMatchResult>> ThreeRightViewCore(string PointNameA, string PointNameB, string DataType, string StartTimeA, string StartTimeB, string StateA, string StateB, int multiple)
        {
            //接受返回数据字符串
            string responseBodyA = "";
            string responseBodyB = "";

            //接受错误信息
            string error = "";
            string[] letterA = PointNameA.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string[] letterB = PointNameB.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string pointA = "";
            for (int i = 0; i < letterA.Length; i++)
            {
                string letter = letterA[i];
                if (StateA == "0")
                {
                    pointA = pointA + "root.KNS.AA5.*" + letter;
                }
                else
                {
                    pointA = pointA + "root.FSS.AA5.*" + letter;
                }

                if (i != letterA.Length - 1) pointA += ",";
            }

            string pointB = "";
            for (int i = 0; i < letterB.Length; i++)
            {
                string letter = letterB[i];

                if (StateB == "0")
                {
                    pointB = pointB + "root.KNS.AA5.*" + letter;
                }
                else
                {
                    pointB = pointB + "root.FSS.AA5.*" + letter;
                }
                if (i != letterB.Length - 1) pointB += ",";
            }

            using (HttpClient client = new HttpClient())
            {

                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var jsonA = "";
                var jsonB = "";

                if (DataType == "0")
                {
                    jsonA = "{\"sql\":\"select last* value from " + pointA + "\" }";
                    jsonB = "{\"sql\":\"select last* value from " + pointB + "\" }";


                }
                else
                {
                    // 测点时间戳不一定对齐整秒（如 KNS 写在 .424 毫秒上），按 [t, t+multiple秒) 区间匹配窗口内的数据；
                    // multiple 为倍速（ThreeRightView 恒传 1，行为与原来一致；ThreeRightViewPlayback 按倍速放宽窗口）
                    DateTime startTimeA = DateTime.Parse(StartTimeA);
                    DateTime startTimeB = DateTime.Parse(StartTimeB);
                    jsonA = "{\"sql\":\"select *  from " + pointA + " where time >=" + startTimeA.ToString("yyyy-MM-dd HH:mm:ss") + " and time <" + startTimeA.AddSeconds(multiple).ToString("yyyy-MM-dd HH:mm:ss") + " limit 50000\" }";
                    jsonB = "{\"sql\":\"select *  from " + pointB + " where time >=" + startTimeB.ToString("yyyy-MM-dd HH:mm:ss") + " and time <" + startTimeB.AddSeconds(multiple).ToString("yyyy-MM-dd HH:mm:ss") + " limit 50000\" }";


                }

                var url = GlobalContext.SystemConfig.IotDBURL;
                var contentA = new StringContent(jsonA, Encoding.UTF8, "application/json");
                var contentB = new StringContent(jsonB, Encoding.UTF8, "application/json");

                try
                {
                    HttpResponseMessage responseA = await client.PostAsync(url, contentA);
                    responseA.EnsureSuccessStatusCode();
                    responseBodyA = await responseA.Content.ReadAsStringAsync();

                    HttpResponseMessage responseB = await client.PostAsync(url, contentB);
                    responseB.EnsureSuccessStatusCode();
                    responseBodyB = await responseB.Content.ReadAsStringAsync();


                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }

            IotDBinfoLow jsonDataA = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBodyA);
            IotDBinfoLow jsonDataB = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBodyB);
            if (DataType == "0")
            {
                List<DeviceMatchResult> deviceMatchResultsA = MatchFssAndReactorThree(jsonDataA);
                List<DeviceMatchResult> deviceMatchResultsB = MatchFssAndReactorThree(jsonDataB);

                // 两侧数量不一致时按下标配对会越界，只合并两侧都有的行
                for (int i = 0; i < deviceMatchResultsA.Count && i < deviceMatchResultsB.Count; i++)
                {
                    deviceMatchResultsA[i].Reactor_Path = deviceMatchResultsB[i].FSS_Path;
                    deviceMatchResultsA[i].Reactor_Value = deviceMatchResultsB[i].FSS_Value;
                    deviceMatchResultsA[i].Reactor_Time = deviceMatchResultsB[i].FSS_Time;
                }

                return deviceMatchResultsA;

            }
            else
            {
                List<DeviceMatchResult> deviceMatchResultsA = MatchFssAndReactorThree(jsonDataA, true);
                List<DeviceMatchResult> deviceMatchResultsB = MatchFssAndReactorThree(jsonDataB, true);

                // 两侧数量不一致时按下标配对会越界，只合并两侧都有的行
                for (int i = 0; i < deviceMatchResultsA.Count && i < deviceMatchResultsB.Count; i++)
                {
                    deviceMatchResultsA[i].Reactor_Path = deviceMatchResultsB[i].FSS_Path;
                    deviceMatchResultsA[i].Reactor_Value = deviceMatchResultsB[i].FSS_Value;
                    deviceMatchResultsA[i].Reactor_Time = deviceMatchResultsB[i].FSS_Time;
                }
                return deviceMatchResultsA;
            }

        }


        public static List<DeviceMatchResult> MatchFssAndReactorThree(IotDBinfoLow dataA, bool ishot = false)
        {
            var result = new List<DeviceMatchResult>();

            // 查询的这一秒没有数据时 IoTDB 返回空 values，直接返回空列表，避免下面按下标取值越界
            if (dataA == null || dataA.values == null || dataA.values.Count == 0)
            {
                return result;
            }

            if (ishot)
            {
                // 取出路径、数值
                var pathsA = dataA.expressions;
                var valuesA = dataA.values;

                // 区间查询的时间戳：取窗口内第一条数据的时间
                string firstRowTime = null;
                if (dataA.timestamps != null && dataA.timestamps.Count > 0 && dataA.timestamps[0] > 0)
                {
                    firstRowTime = DateTimeOffset.FromUnixTimeMilliseconds(dataA.timestamps[0]).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                }

                var reactorDicA = new Dictionary<string, (string path, string value)>();

                for (int i = 0; i < pathsA.Count; i++)
                {
                    var pathA = pathsA[i];
                    var valueA = valuesA[i];
                    // 区间查询每列可能返回多条，取这一秒窗口内的第一条；空列跳过
                    //（原写法 valueA[i] 在多测点且每列只有 1 条数据时会越界）
                    if (valueA == null || valueA.Count == 0) continue;
                    var codeA = ExtractDeviceCode(pathA);
                    if (string.IsNullOrEmpty(codeA)) continue;
                    reactorDicA[codeA] = (pathA, valueA[0]);
                }
                foreach (var key in reactorDicA.Keys)
                {
                    result.Add(new DeviceMatchResult
                    {
                        DeviceCode = key,
                        FSS_Path = reactorDicA[key].path,
                        FSS_Value = double.Parse(reactorDicA[key].value).ToString("F3"),
                        FSS_Time = firstRowTime,
                    });
                }

            }
            else
            {
                // 取出路径、数值
                var pathsA = dataA.values[0];
                var valuesA = dataA.values[1];

                var reactorDicA = new Dictionary<string, (string path, string value, string time)>();

                for (int i = 0; i < pathsA.Count; i++)
                {
                    var pathA = pathsA[i];
                    var valueA = valuesA[i];
                    var codeA = ExtractDeviceCode(pathA);
                    if (string.IsNullOrEmpty(codeA)) continue;
                    reactorDicA[codeA] = (pathA, valueA, GetColumnTime(dataA, i));
                }
                foreach (var key in reactorDicA.Keys)
                {
                    result.Add(new DeviceMatchResult
                    {
                        DeviceCode = key,
                        FSS_Path = reactorDicA[key].path,
                        FSS_Value = double.Parse(reactorDicA[key].value).ToString("F3"),
                        FSS_Time = reactorDicA[key].time,
                    });
                }


            }
            return result;
        }


        // [ApiExplorerSettings(IgnoreApi = true)] // 让Swagger忽略这个接口
        /// <summary>
        ///  影子云接口
        /// </summary>
        /// <param name="Source">来源(0:KNS;1:3K）</param>
        /// <param name="PointName">点名（5ABP027SN）</param>
        /// <param name="StartTime">开始时间（2026-04-01 15:20:52）</param>
        /// <param name="EndTime">结束时间（2026-04-30 15:20:52）</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IotDBinfoLow> ShadowCloudData([FromQuery] string Source, [FromQuery] string PointName, [FromQuery] string StartTime, [FromQuery] string EndTime)
        {

            string[] letterA = PointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string pointA = "";
            for (int i = 0; i < letterA.Length; i++)
            {
                string letter = letterA[i];
                if (Source == "0")
                {
                    pointA = pointA + "root.KNS.AA5.*" + letter;
                }
                else
                {
                    pointA = pointA + "root.FSS.AA5.*" + letter;
                }

                if (i != letterA.Length - 1) pointA += ",";
            }
            //接受返回数据字符串
            string responseBody = "";

            //接受错误信息
            string error = "";
            IotDBinfoLow jsonData = null;
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");

                //定义query接口
                var url = GlobalContext.SystemConfig.IotDBURL;
                try
                {
                    // 按时间段自适应分段拉取，大时间段不丢数据
                    jsonData = await IotDBSegmentedQuery.QueryAsync(client, url, pointA, DateTime.Parse(StartTime), DateTime.Parse(EndTime));
                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }
            return jsonData;

        }

        /// <summary>
        ///  三维灵活查询接口（POST）
        ///  请求体为一组或多组查询条件，每组 = 点名(逗号分隔) + 来源(0:KNS;1:FSS) + 时间段；
        ///  返回数组与请求组顺序一一对应，某组失败或无数据时该组 Data 为 null，不影响其他组
        /// </summary>
        /// <param name="request">查询组集合</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<FlexQueryResult>> FlexQueryData([FromBody] FlexQueryRequest request)
        {
            return await ExecuteFlexQueries(request?.Queries);
        }

        /// <summary>
        ///  三维灵活查询接口（GET，供三维 url.json 模板方式调用）
        ///  支持任意多组，用索引参数传递，每组 = 点名(逗号分隔) + 来源(0:KNS;1:FSS) + 起止时间；
        ///  每个点的时间段/来源都可以不同，一个点一组或同条件合并成一组均可；
        ///  示例：?queries[0].pointNames=5ABP001MT&queries[0].source=0&queries[0].startTime=...&queries[0].endTime=...
        ///        &queries[1].pointNames=5ABP002MT&queries[1].source=1&queries[1].startTime=...&queries[1].endTime=...
        ///  返回数组与请求组顺序一一对应，某组失败或无数据时该组 Data 为 null，不影响其他组
        /// </summary>
        /// <param name="queries">查询组集合（索引参数绑定）</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<FlexQueryResult>> FlexQueryData([FromQuery] List<FlexQueryGroup> queries)
        {
            return await ExecuteFlexQueries(queries);
        }

        /// <summary>
        ///  三维灵活查询接口（GET 单组扁平参数版，便于 Swagger 等工具直接测试）
        ///  只查一组：点名(逗号分隔) + 来源(0:KNS;1:FSS) + 起止时间；
        ///  多组查询请使用 FlexQueryData（索引参数版或 POST 版）
        /// </summary>
        /// <param name="pointNames">点名（逗号分隔）</param>
        /// <param name="source">来源（0:KNS;1:FSS）</param>
        /// <param name="startTime">开始时间（2026-11-01 00:00:00）</param>
        /// <param name="endTime">结束时间（2026-11-20 00:00:00）</param>
        /// <returns>单元素数组，结构与 FlexQueryData 一致</returns>
        [HttpGet]
        public async Task<List<FlexQueryResult>> FlexQueryDataSingle(
            [FromQuery] string pointNames, [FromQuery] string source,
            [FromQuery] string startTime, [FromQuery] string endTime)
        {
            List<FlexQueryGroup> queries = new List<FlexQueryGroup>
            {
                new FlexQueryGroup { PointNames = pointNames, Source = source, StartTime = startTime, EndTime = endTime }
            };
            return await ExecuteFlexQueries(queries);
        }

        /// <summary>
        /// 灵活查询核心逻辑：逐组查询 IoTDB，单组失败不影响其他组
        /// </summary>
        private async Task<List<FlexQueryResult>> ExecuteFlexQueries(List<FlexQueryGroup> queries)
        {
            List<FlexQueryResult> results = new List<FlexQueryResult>();
            if (queries == null || queries.Count == 0)
            {
                return results;
            }

            var client = _httpClientFactory.CreateClient("IotDBClient");
            var url = GlobalContext.SystemConfig.IotDBURL;

            foreach (var query in queries)
            {
                FlexQueryResult result = new FlexQueryResult
                {
                    Source = query?.Source,
                    PointNames = query?.PointNames
                };
                results.Add(result);

                try
                {
                    // 1. 参数校验（不合格则该组 Data 保持 null）
                    if (query == null || string.IsNullOrWhiteSpace(query.PointNames))
                    {
                        _logger.LogWarning("FlexQueryData 存在空点名的查询组");
                        continue;
                    }
                    if (!DateTime.TryParse(query.StartTime, out DateTime start)
                        || !DateTime.TryParse(query.EndTime, out DateTime end))
                    {
                        _logger.LogWarning("FlexQueryData 时间格式错误, PointNames: {PointNames}", query.PointNames);
                        continue;
                    }

                    // 2. 拆点名、拼 IoTDB 路径（0:KNS；其他:FSS）
                    string prefix = query.Source == "0" ? "root.KNS.AA5.*" : "root.FSS.AA5.*";
                    string[] letters = query.PointNames.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
                    var sb = new StringBuilder();
                    int added = 0;
                    foreach (string letter in letters)
                    {
                        string clean = Regex.Replace(letter.Trim(), @"[^a-zA-Z0-9_]", "");
                        if (string.IsNullOrEmpty(clean)) continue;
                        if (added > 0) sb.Append(',');
                        sb.Append(prefix).Append(clean);
                        added++;
                    }
                    if (added == 0)
                    {
                        _logger.LogWarning("FlexQueryData 无有效点名, PointNames: {PointNames}", query.PointNames);
                        continue;
                    }

                    // 3. 按时间段自适应分段拉取（与 ShadowCloudData 相同的查询方式），大时间段不丢数据；
                    // 分多段时总耗时会超过单次的 30 秒，超时放宽到 5 分钟
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(
                        CancellationToken.None,
                        HttpContext?.RequestAborted ?? CancellationToken.None);
                    cts.CancelAfter(TimeSpan.FromMinutes(5));

                    result.Data = await IotDBSegmentedQuery.QueryAsync(client, url, sb.ToString(), start, end, cts.Token);
                }
                catch (Exception ex)
                {
                    // 单组失败只影响该组（Data 为 null），不中断其他组
                    _logger.LogError(ex, "FlexQueryData 查询失败, PointNames: {PointNames}, Source: {Source}", query?.PointNames, query?.Source);
                }
            }

            return results;
        }

        /// <param name="PointName">点名（多个点名用逗号分隔）</param>
        /// <param name="Time">时间（2026-05-11 08:11:47）</param>
        /// <returns></returns>
        [HttpGet]
        public async Task<List<DeviceMatchResult>> ThreeSmallWindow([FromQuery] string PointName, [FromQuery] string Time)
        {
            string[] letters = PointName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string point = "";
            for (int i = 0; i < letters.Length; i++)
            {
                string letter = letters[i];
                point = point + "root.KNS.AA5.*" + letter + "*," + "root.FSS.AA5.*" + letter + "*";

                if (i != letters.Length - 1) point += ",";
            }
            string responseBody = "";
            string error = "";
            using (HttpClient client = new HttpClient())
            {

                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var json = "";
                //json = "{\"sql\":\"select last* value from " + point + " limit 9000\" }";

                if (!string.IsNullOrWhiteSpace(Time))
                {
                    json = "{\"sql\":\"select last* value from " + point + " where time =" + DateTime.Parse(Time).ToString("yyyy-MM-dd HH:mm:ss") + "\" }";

                }
                else
                {
                    json = "{\"sql\":\"select last* value from " + point + "\" }";
                }
                var url = GlobalContext.SystemConfig.IotDBURL;

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }

            IotDBinfoLow jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            if (jsonData != null)
            {
                List<DeviceMatchResult> deviceMatchResults = MatchFssAndReactor(jsonData, ' ');
                return deviceMatchResults;
            }
            return null;
        }


        /// <summary>
        /// 第一层点数据
        /// </summary>
        /// <param name="PointName">点名</param>
        /// <param name="Time">时间（2026-05-11 08:11:47）</param>
        /// <param name="differencePercent">量程(默认5)</param>
        /// <returns></returns>
        /// <summary>
        /// 一层影子云数据（KNS/FSS 同名对比 + 服务端报警判断）。
        /// </summary>
        /// <param name="PointName">点名（逗号分隔，自动拼 root.KNS.AA5.* / root.FSS.AA5.* 双库前缀）</param>
        /// <param name="Time">历史查询时刻（不传=实时最新值）</param>
        /// <param name="differencePercent">未使用（历史遗留死参数）</param>
        /// <param name="Multiple">倍速（可选，默认1）：带 Time 时查询窗口由 [T, T+1秒) 扩为 [T, T+Multiple秒)，取窗口内最新值；
        /// 调用方把 Time 游标按 Multiple 秒步进即可实现倍速回放，窗口放宽后毫秒不对齐整秒的测点也不易查空</param>
        /// <param name="Stop">是否停止（可选，"1"=停止）：停止时直接返回空列表，不查询 IoTDB</param>
        /// <param name="TimeKNS">KNS 侧查询时刻（可选，不传回退到 Time）：与 TimeFSS 不同时拆成两条 SQL 分别查双库</param>
        /// <param name="TimeFSS">FSS 侧查询时刻（可选，不传回退到 Time）</param>
        /// 
        [HttpGet]
        public async Task<List<DeviceMatchResult>> ShadowCloudData2([FromQuery] string PointName, [FromQuery] string Time, [FromQuery] string differencePercent = "5", [FromQuery] string Multiple = null, [FromQuery] string Stop = null, [FromQuery] string TimeKNS = null, [FromQuery] string TimeFSS = null)
        {
            // 停止：不查 IoTDB，直接返回空（与 ThreeRightViewPlayback 的 Stop 语义一致）
            if (Stop == "1")
            {
                return new List<DeviceMatchResult>();
            }

            // 倍速：默认 1，非法值按 1 处理
            int multiple = 1;
            if (!string.IsNullOrWhiteSpace(Multiple))
            {
                int.TryParse(Multiple, out multiple);
                if (multiple < 1) multiple = 1;
            }

            // 两侧时间段可独立：TimeKNS/TimeFSS 缺省回退到 Time（与 GetIOTDBThreeKNSAnd3K1 的分时段回退一致）
            string timeKNS = string.IsNullOrWhiteSpace(TimeKNS) ? Time : TimeKNS;
            string timeFSS = string.IsNullOrWhiteSpace(TimeFSS) ? Time : TimeFSS;

            //接受返回数据字符串
            string responseBody = "";
            string responseBodyFSS = "";
            //接受错误信息
            string error = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义query接口
                var url = GlobalContext.SystemConfig.IotDBURL;
                try
                {
                    if (timeKNS == timeFSS)
                    {
                        // 两侧同时刻（含实时模式：都为空）：一条 SQL 查双库，保持原有行为
                        var json = BuildLastSql("root.KNS.AA5.*" + PointName + ",root.FSS.AA5.*" + PointName, timeKNS, multiple);
                        var content = new StringContent(json, Encoding.UTF8, "application/json");
                        HttpResponseMessage response = await client.PostAsync(url, content);
                        response.EnsureSuccessStatusCode();
                        responseBody = await response.Content.ReadAsStringAsync();
                    }
                    else
                    {
                        // 两侧时间段不同：拆两条 SQL 分别查 KNS、FSS，各自走各自的时间窗，返回前合并
                        var jsonKNS = BuildLastSql("root.KNS.AA5.*" + PointName, timeKNS, multiple);
                        var jsonFSS = BuildLastSql("root.FSS.AA5.*" + PointName, timeFSS, multiple);

                        var contentKNS = new StringContent(jsonKNS, Encoding.UTF8, "application/json");
                        HttpResponseMessage responseKNS = await client.PostAsync(url, contentKNS);
                        responseKNS.EnsureSuccessStatusCode();
                        responseBody = await responseKNS.Content.ReadAsStringAsync();

                        var contentFSS = new StringContent(jsonFSS, Encoding.UTF8, "application/json");
                        HttpResponseMessage responseFSS = await client.PostAsync(url, contentFSS);
                        responseFSS.EnsureSuccessStatusCode();
                        responseBodyFSS = await responseFSS.Content.ReadAsStringAsync();
                    }
                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }

            IotDBinfoLow jsonData;
            if (!string.IsNullOrEmpty(responseBodyFSS))
            {
                // 合并双库结果（KNS 在前、FSS 在后，与单条 SQL 查双库的列顺序一致）
                jsonData = MergeLastResults(
                    JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody),
                    JsonConvert.DeserializeObject<IotDBinfoLow>(responseBodyFSS));
            }
            else
            {
                jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            }
            Param_RangeService Param_RangeService = new Param_RangeService();
            if (jsonData != null)
            {
                List<DeviceMatchResult> deviceMatchResults = MatchFssAndReactor(jsonData, ' ', false, true);

                foreach (var item in deviceMatchResults)
                {
                    // 只有单边数据时无法对比，跳过报警判断，不影响数据返回
                    if (item.FSS_Value == null || item.Reactor_Value == null)
                    {
                        item.IsAlert = null;
                        continue;
                    }
                    // 与左边界面规则一致：配了量程就除量程算百分比，没配量程直接比原始差值
                    float diff = Math.Abs(float.Parse(item.FSS_Value) - float.Parse(item.Reactor_Value));
                    Param_RangeEntity param = await Param_RangeService.GetRangeEntity(item.DeviceCode);
                    if (param != null && ((float)param.Range - (float)param.RangeMin) != 0)
                    {
                        diff = diff / ((float)param.Range - (float)param.RangeMin) * 100;
                    }
                    param_ThresholdService param_ThresholdService = new param_ThresholdService();
                    var param_Threshold = await param_ThresholdService.GetNameEntity(item.DeviceCode);
                    if (param_Threshold != null)
                    {
                        if (diff > param_Threshold.Value)
                        {
                            item.IsAlert = true;
                            item.WarningValue = param_Threshold.Value;

                        }
                        else
                        {
                            item.IsAlert = false;
                            item.WarningValue = param_Threshold.Value;
                        }
                    }
                    else
                    {
                        item.IsAlert = null;
                    }
                    
                }

                return deviceMatchResults;
            }
            return null;
        }

        /// <summary>
        /// 拼 last* 查询 SQL：time 为空查最新值；否则按 [time, time+multiple秒) 区间查，last* 取窗口内最新值
        /// （测点时间戳不一定对齐整秒，区间查询避免 time= 精确匹配毫秒查空）
        /// </summary>
        private static string BuildLastSql(string paths, string time, int multiple)
        {
            if (string.IsNullOrWhiteSpace(time))
            {
                return "{\"sql\":\"select last* value from " + paths + "\" }";
            }
            DateTime startTime = DateTime.Parse(time);
            return "{\"sql\":\"select last* value from " + paths + " where time >=" + startTime.ToString("yyyy-MM-dd HH:mm:ss") + " and time <" + startTime.AddSeconds(multiple).ToString("yyyy-MM-dd HH:mm:ss") + "\" }";
        }

        /// <summary>
        /// 合并两次 last* 查询的结果（values/timestamps 均为与各列并行的行结构，逐行拼接）
        /// </summary>
        private static IotDBinfoLow MergeLastResults(IotDBinfoLow a, IotDBinfoLow b)
        {
            if (a == null || a.values == null || a.values.Count == 0) return b;
            if (b == null || b.values == null || b.values.Count == 0) return a;

            var merged = new IotDBinfoLow
            {
                expressions = a.expressions,
                column_names = a.column_names,
                data_types = a.data_types,
                timestamps = new List<long>(),
                values = new List<List<string>>()
            };
            int rows = Math.Max(a.values.Count, b.values.Count);
            for (int i = 0; i < rows; i++)
            {
                var row = new List<string>();
                if (i < a.values.Count && a.values[i] != null) row.AddRange(a.values[i]);
                if (i < b.values.Count && b.values[i] != null) row.AddRange(b.values[i]);
                merged.values.Add(row);
            }
            if (a.timestamps != null) merged.timestamps.AddRange(a.timestamps);
            if (b.timestamps != null) merged.timestamps.AddRange(b.timestamps);
            return merged;
        }

        /// <summary>
        /// 特征量数据
        /// </summary>
        /// <param name="FeatureQuantityName">特征量点名</param>
        /// <param name="Time">时间（2026-05-11 08:11:47）</param>
        /// <param name="Limit">数量（默认 1）</param>
        /// <returns></returns>
        /// 
        [HttpGet]
        public async Task<IotDBinfoLow> FeatureQuantityData([FromQuery] string FeatureQuantityName, [FromQuery] string Time, [FromQuery] string Limit = "1")
        {
            string[] letters = FeatureQuantityName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            string point = "";
            for (int i = 0; i < letters.Length; i++)
            {
                string letter = letters[i];
                point = point + "root.FSS.AA5.*" + letter + "*";

                if (i != letters.Length - 1) point += ",";
            }
            //接受返回数据字符串
            string responseBody = "";
            //接受错误信息
            string error = "";
            using (HttpClient client = new HttpClient())
            {
                // 添加Authorization头root.test_group.test_device
                client.DefaultRequestHeaders.Add("Authorization", "cm9vdDpyb290");
                //定义查询语句 
                var json = "";
                if (!string.IsNullOrWhiteSpace(Time))
                {
                    json = "{\"sql\":\"select * from " + point + " where time =" + DateTime.Parse(Time).ToString("yyyy-MM-dd HH:mm:ss") + " limit " + Limit + "\" }";
                }
                else
                {
                    json = "{\"sql\":\"select last* from " + point + "\" }";
                }

                //定义query接口
                var url = GlobalContext.SystemConfig.IotDBURL;
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                try
                {
                    HttpResponseMessage response = await client.PostAsync(url, content);
                    response.EnsureSuccessStatusCode();
                    responseBody = await response.Content.ReadAsStringAsync();
                }
                catch (HttpRequestException e)
                {
                    error = e.Message;
                }
            }
            IotDBinfoLow jsonData = JsonConvert.DeserializeObject<IotDBinfoLow>(responseBody);
            return jsonData;
        }


        /// <summary>
        /// 各个系统的报警数量，以及24小时之前新增的报警数
        /// </summary>
        /// <param name="SYSName">（ABP，AHP）</param>
        /// <returns></returns>
        /// 
        [HttpGet]
        public async Task<List<SYSNewAtler>> SYSNewAtlers(string SYSName)
        {
            List<SYSNewAtler> sYSNewAtlerList = new List<SYSNewAtler>();
            string[] letters = SYSName.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var item in letters)
            {
                SYSNewAtler sYSNewAtler = new SYSNewAtler();
                List<ParamAlertsEntity> paramAlertsEntities = new List<ParamAlertsEntity>();
                paramAlertsEntities = await paramAlertsService.GetListNumber(item);
                sYSNewAtler.Name = item;
                sYSNewAtler.number = paramAlertsEntities.Count;
                DateTime dateTime = DateTime.Now;
                DateTime odldateTime = DateTime.Today;
                sYSNewAtler.addnumber = paramAlertsEntities.Count(t => t.BaseCreateTime < DateTime.Now && t.BaseCreateTime > odldateTime);
                sYSNewAtlerList.Add(sYSNewAtler);
            }
            return sYSNewAtlerList;

        }

        /// <summary>
        /// 获取量程
        /// </summary>
        /// <param name="Name"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<string> GetThresholdValue(string Name)
        {
            param_ThresholdService param_ThresholdService= new param_ThresholdService();
            var  param_Threshold = await param_ThresholdService.GetNameEntity(Name);
            if (param_Threshold != null)
            {
                return param_Threshold.Value.ToString();
            }
            else
            { 
                return "未知阈值";
            }            
        }

        [HttpGet]
        public async Task<string> UpdataThresholdValue(string Name,string Value)
        {
            param_ThresholdService param_ThresholdService = new param_ThresholdService();
            try
            {
                await param_ThresholdService.UpdataSaveNameForm(Name, Value);
                return "success";
            }
            catch (Exception ex) 
            { 
                return ex.ToString();           
            }
            
           
        }



    }
}
