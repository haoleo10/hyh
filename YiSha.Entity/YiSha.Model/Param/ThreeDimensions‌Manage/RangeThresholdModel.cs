using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using YiSha.Util;

namespace YiSha.Model.Param.ThreeDimensions‌Manage
{
    /// <summary>
    /// 创 建：admin
    /// 日 期：2026-11-30
    /// 描 述：量程+报警阈值 查询结果类（三层数据配置历史数据页面用）
    /// </summary>
    public class RangeThresholdModel
    {
        /// <summary>
        /// 量程上限
        /// </summary>
        public float? Range { get; set; }

        /// <summary>
        /// 量程下限（最小量程）
        /// </summary>
        public float? RangeMin { get; set; }

        /// <summary>
        /// 报警阈值（百分比）
        /// </summary>
        public int? Threshold { get; set; }
    }
}
