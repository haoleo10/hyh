using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading.Tasks;
using YiSha.Data;
using YiSha.Data.Repository;
using YiSha.Entity.ThreeDimensions‌Manage;
using YiSha.Model.Param.ThreeDimensions‌Manage;
using YiSha.Util;
using YiSha.Util.Extension;
using YiSha.Util.Model;

namespace YiSha.Service.ThreeDimensions‌Manage
{
    /// <summary>
    /// 描 述：预报警列表服务类
    /// </summary>
    public class PreAlertsService : RepositoryFactory
    {
        #region 获取数据
        public async Task<List<PreAlertsEntity>> GetList(ListParamAlertsListParam param, string AlarmLayer, string SYS)
        {
            var expression = ListFilter(param, AlarmLayer, SYS);
            var list = await this.BaseRepository().FindList(expression);
            return list.OrderByDescending(t => t.BaseCreateTime).ToList();
        }

        public async Task<List<PreAlertsEntity>> GetPageList(ListParamAlertsListParam param, Pagination pagination, string AlarmLayer, string SYS, long? sinceId = null)
        {
            var expression = ListFilter(param, AlarmLayer, SYS);
            // sinceId：页面打开时的水位线，只返回之后新写入的预报警（打开前的一律不显示）
            if (sinceId.HasValue)
            {
                expression = expression.And(t => t.Id > sinceId.Value);
            }
            var list = await this.BaseRepository().FindList(expression, pagination);
            return list.ToList();
        }

        /// <summary>
        /// 取当前预报警表中最大 Id，作为页面打开时的时间水位线（Id 自增，等价于"当前时间戳"）
        /// </summary>
        public async Task<long> GetMaxId()
        {
            var expression = LinqExtensions.True<PreAlertsEntity>();
            var list = await this.BaseRepository().FindList(expression, new Pagination { PageIndex = 1, PageSize = 1 });
            return list.FirstOrDefault()?.Id ?? 0;
        }

        public async Task<PreAlertsEntity> GetEntity(long id)
        {
            return await this.BaseRepository().FindEntity<PreAlertsEntity>(id);
        }

        /// <summary>
        /// AlertBJ 去重查询（按层级+系统过滤未删除记录）
        /// </summary>
        public async Task<List<PreAlertsEntity>> GetLists(string AlarmLayer, string SYS)
        {
            var expressionFS = LinqExtensions.True<PreAlertsEntity>();

            if (AlarmLayer == "1")
            {

            }
            else if (AlarmLayer == "2")
            {
                expressionFS = expressionFS.And(t => t.AlarmLayer == int.Parse(AlarmLayer) && t.Source_SYS.Contains(SYS));
            }
            else if (AlarmLayer == "3")
            {
                string[] idArr = TextHelper.SplitToArray<string>(SYS, ',');
                expressionFS = expressionFS.And(t => idArr.Contains(t.Param_Key));
            }

            List<PreAlertsEntity> list = this.BaseRepository().IQueryable(expressionFS).ToList();
            return list;
        }
        #endregion

        #region 提交数据
        public async Task SaveForm(PreAlertsEntity entity)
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

        /// <summary>
        /// 更新预报警状态（1:已确认报警；2:已萃取；3:已超时重报）
        /// </summary>
        public async Task UpdateStatus(long id, int status)
        {
            PreAlertsEntity entity = await this.BaseRepository().FindEntity<PreAlertsEntity>(id);
            if (entity != null)
            {
                entity.Status = status;
                await entity.Modify();
                await this.BaseRepository().Update(entity);
            }
        }

        /// <summary>
        /// 超时未处理重报：按测点（AlarmLayer+Source_SYS+Param_Key）分组，
        /// 仅当该测点最新一条未处理记录已超过 timeoutMinutes 分钟时，复制一条新记录
        /// （Status=0，Remark="超时未处理重报"，报警时间为当前时间），并置为已重报（Status=3）；
        /// 同测点更早的未处理积压记录直接置 Status=3 不再显示（不复制）。
        /// 即每个测点任意时刻最多只有一条可见的未处理预报警，重报只是催办提醒，
        /// 复制的值和两侧数据时间戳保持原报警内容，不代表新的报警数据。
        /// （2026-12-02 修复：旧版对每条积压记录都复制，遇到大量积压时会指数级刷库）
        /// </summary>
        public async Task RemindTimeoutUnprocessed(int timeoutMinutes = 30)
        {
            DateTime limit = DateTime.Now.AddMinutes(-timeoutMinutes);
            var expression = LinqExtensions.True<PreAlertsEntity>();
            expression = expression.And(t => t.Status == 0);
            List<PreAlertsEntity> unprocessedList = this.BaseRepository().IQueryable(expression).ToList();

            foreach (IGrouping<(int?, string, string), PreAlertsEntity> group in
                     unprocessedList.GroupBy(t => (t.AlarmLayer, t.Source_SYS, t.Param_Key)))
            {
                List<PreAlertsEntity> ordered = group.OrderByDescending(t => t.BaseCreateTime).ToList();
                PreAlertsEntity latest = ordered[0];

                // 同测点更早的未处理积压：直接置已重报，不复制（顺手清理历史积压）
                foreach (PreAlertsEntity old in ordered.Skip(1))
                {
                    await UpdateStatus(old.Id.Value, 3);
                }

                // 最新一条未超时：本轮不重报
                if (latest.BaseCreateTime > limit)
                {
                    continue;
                }

                PreAlertsEntity copy = new PreAlertsEntity
                {
                    Name = latest.Name,
                    Param_Key = latest.Param_Key,
                    Param_Value = latest.Param_Value,
                    Param_Value1 = latest.Param_Value1,
                    Param_Value_Time = latest.Param_Value_Time,
                    Param_Value1_Time = latest.Param_Value1_Time,
                    Source_SYS = latest.Source_SYS,
                    AlarmLayer = latest.AlarmLayer,
                    Remark = "超时未处理重报"
                    // BaseCreateTime 由 Create() 置为当前时间，作为下一轮 30 分钟计时起点，
                    // 也让重报记录排在列表前面
                };
                await SaveForm(copy);
                await UpdateStatus(latest.Id.Value, 3);
            }
        }

        public async Task DeleteForm(string ids)
        {
            long[] idArr = TextHelper.SplitToArray<long>(ids, ',');
            await this.BaseRepository().Delete<PreAlertsEntity>(idArr);
        }
        #endregion

        #region 私有方法
        private Expression<Func<PreAlertsEntity, bool>> ListFilter(ListParamAlertsListParam param, string AlarmLayer, string SYS)
        {
            string[] idArr = null;
            if (!string.IsNullOrWhiteSpace(SYS))
            {
                idArr = TextHelper.SplitToArray<string>(SYS, ',');
            }

            var expression = LinqExtensions.True<PreAlertsEntity>();
            // 只显示未确认（Status=0）的预报警
            expression = expression.And(t => t.Status == 0);
            if (AlarmLayer == "2" && !string.IsNullOrWhiteSpace(SYS))
            {
                expression = expression.And(t => t.AlarmLayer == int.Parse(AlarmLayer) && t.Source_SYS.Contains(SYS));
            }

            if (AlarmLayer == "3")
            {
                expression = expression.And(t => t.AlarmLayer == int.Parse(AlarmLayer) && idArr.Contains(t.Param_Key));
            }
            return expression;
        }
        #endregion
    }
}
