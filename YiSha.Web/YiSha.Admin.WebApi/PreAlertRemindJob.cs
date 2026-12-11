using System;
using System.Threading.Tasks;
using YiSha.Service.ThreeDimensionsManage;
using YiSha.Util;

namespace YiSha.Admin.WebApi
{
    /// <summary>
    /// 预报警超时未处理重报任务（2026-12-01 客户需求）：
    /// 每隔 ScanInterval 扫描一次，超过 TimeoutMinutes 分钟仍未处理（Status=0）的预报警，
    /// 复制一条新记录（Status=0，Remark="超时未处理重报"）并把原记录置为已重报（Status=3）。
    /// 异常只记录日志，绝不影响 WebApi 进程。
    /// </summary>
    public static class PreAlertRemindJob
    {
        /// <summary>
        /// 扫描间隔（比超时时间短，保证重报及时）
        /// </summary>
        private static readonly TimeSpan ScanInterval = TimeSpan.FromMinutes(5);

        /// <summary>
        /// 未处理超时时间（分钟）
        /// </summary>
        private const int TimeoutMinutes = 30;

        public static void Start()
        {
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        await new PreAlertsService().RemindTimeoutUnprocessed(TimeoutMinutes);
                    }
                    catch (Exception ex)
                    {
                        LogHelper.Error(ex);
                    }
                    await Task.Delay(ScanInterval);
                }
            });
        }
    }
}
