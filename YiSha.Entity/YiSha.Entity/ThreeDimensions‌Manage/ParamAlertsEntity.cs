using System;
using Newtonsoft.Json;
using System.ComponentModel.DataAnnotations.Schema;
using YiSha.Util;

namespace YiSha.Entity.ThreeDimensions‌Manage
{
    /// <summary>
    /// 创 建：admin
    /// 日 期：2026-05-19 10:58
    /// 描 述：报警列表实体类
    /// </summary>
    [Table("param_alerts")]
    public class ParamAlertsEntity : BaseExtensionEntity
    {
        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public string Name { get; set; }
        /// <summary>
        /// 参数
        /// </summary>
        /// <returns></returns>
        public string Param_Key { get; set; }
        /// <summary>
        /// 值(3K)
        /// </summary>
        /// <returns></returns>
        public string Param_Value { get; set; }
        /// <summary>
        /// 值(KNS)
        /// </summary>
        /// <returns></returns>
        public string Param_Value1 { get; set; }

        /// <summary>
        /// 值(3K)的数据时间戳（与报警时间 BaseCreateTime 区分）
        /// </summary>
        public DateTime? Param_Value_Time { get; set; }

        /// <summary>
        /// 值(KNS)的数据时间戳（与报警时间 BaseCreateTime 区分）
        /// </summary>
        public DateTime? Param_Value1_Time { get; set; }

        /// <summary>
        /// 所属系统
        /// </summary>
        /// <returns></returns>
        public string Source_SYS { get; set; }
        /// <summary>
        /// 备注
        /// </summary>
        /// <returns></returns>
        public string Remark { get; set; }

        public int? AlarmLayer { get; set; }

        /// <summary>
        /// 状态（0:未上传贴吧；1:已上传贴吧），列表只显示未上传的
        /// </summary>
        public int Status { get; set; }
    }
}
