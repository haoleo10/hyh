using System;
using System.Linq;
using System.Text;
using System.Data.Common;
using System.Linq.Expressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using YiSha.Util;
using YiSha.Util.Extension;
using YiSha.Util.Model;
using YiSha.Data;
using YiSha.Data.Repository;
using YiSha.Entity.ThreeDimensions‌Manage;
using YiSha.Model.Param.ThreeDimensions‌Manage;

namespace YiSha.Service.ThreeDimensions‌Manage
{
    /// <summary>
    /// 创 建：admin
    /// 日 期：2026-06-17 14:39
    /// 描 述：萃取服务类
    /// </summary>
    public class AlertExtractionService :  RepositoryFactory
    {
        #region 获取数据
        public async Task<List<AlertExtractionEntity>> CompleteGetPageListJson(AlertExtractionListParam param, Pagination pagination)
        {
            var expression = CompleteListFilter(param);
            var list = await this.BaseRepository().FindList(expression, pagination);
            return list.ToList();
        }

        public async Task<AlertExtractionEntity> GetEntity(long id)
        {
            return await this.BaseRepository().FindEntity<AlertExtractionEntity>(id);
        }
        #endregion

        #region 提交数据
        public async Task SaveForm(AlertExtractionEntity entity)
        {
            if (entity.Id.IsNullOrZero())
            {
                await entity.Create();
                await this.BaseRepository().Insert(entity);
            }
            else
            {
                await entity.Modify();
                await this.BaseRepository().Update(entity);
            }
        }

        public async Task DeleteForm(string ids)
        {
            long[] idArr = TextHelper.SplitToArray<long>(ids, ',');
            await this.BaseRepository().Delete<AlertExtractionEntity>(idArr);
        }


        public async Task Extraction(string id)
        {
            // 从预报警表读取记录，直接写入报警列表（param_alerts），并把预报警标记为已萃取（Status=2）
            // 萃取表 param_alert_extraction 不再写入（确认萃取页已取消，与"确认报警"同为一步式）
            PreAlertsEntity preAlertsEntity = await this.BaseRepository().FindEntity<PreAlertsEntity>(long.Parse(id));

            ParamAlertsEntity alarm = new ParamAlertsEntity
            {
                Name = preAlertsEntity.Name,
                Param_Key = preAlertsEntity.Param_Key,
                Param_Value = preAlertsEntity.Param_Value,
                Param_Value1 = preAlertsEntity.Param_Value1,
                Param_Value_Time = preAlertsEntity.Param_Value_Time,
                Param_Value1_Time = preAlertsEntity.Param_Value1_Time,
                Source_SYS = preAlertsEntity.Source_SYS,
                Remark = preAlertsEntity.Remark,
                AlarmLayer = preAlertsEntity.AlarmLayer,
                // 保留原始报警产生时间
                BaseCreateTime = preAlertsEntity.BaseCreateTime
            };
            ParamAlertsService paramAlertsService = new ParamAlertsService();
            await paramAlertsService.SaveForm(alarm);

            PreAlertsService preAlertsService = new PreAlertsService();
            await preAlertsService.UpdateStatus(preAlertsEntity.Id.Value, 2);
        }

        #endregion

        #region 私有方法
        private Expression<Func<AlertExtractionEntity, bool>> CompleteListFilter(AlertExtractionListParam param)
        {
            var expression = LinqExtensions.True<AlertExtractionEntity>();
            expression = expression.And(t => t.Status == 2);
            if (param != null)
            {
            }
            return expression;
        }
        #endregion
    }
}
