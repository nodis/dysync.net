using SqlSugar;

namespace dy.net.model.entity
{
    /// <summary>
    /// 视频库管理设置（单行表）：统一下载根、目录结构、作者自定义文件夹优先级、回收站位置。
    /// </summary>
    [SugarTable(TableName = "dy_library_setting")]
    public class LibrarySetting
    {
        [SugarColumn(IsPrimaryKey = true, Length = 100)]
        public string Id { get; set; }

        /// <summary>是否启用统一下载根：收藏、喜欢、关注三类共用同一个根目录</summary>
        public bool UnifiedRootEnabled { get; set; }

        /// <summary>统一下载根路径，默认 /app/all，需要在 docker compose 里把宿主目录映射过来</summary>
        [SugarColumn(IsNullable = true, Length = 500)]
        public string UnifiedRootPath { get; set; }

        /// <summary>目录结构：author 按作者 / month 按发布年月 / flat 平铺</summary>
        [SugarColumn(IsNullable = true, Length = 20)]
        public string Layout { get; set; }

        /// <summary>作者自定义文件夹与统一根的关系：root 统一根优先 / custom 自定义文件夹优先（仍留在各自来源根）</summary>
        [SugarColumn(IsNullable = true, Length = 20)]
        public string SavePathPriority { get; set; }

        /// <summary>新下载的作者目录名是否优先使用关注列表里填写的备注名</summary>
        public bool PreferRemarkForNaming { get; set; }

        /// <summary>回收站根目录，留空表示自动选择：启用统一根时放在统一根下，否则放在各来源根下</summary>
        [SugarColumn(IsNullable = true, Length = 500)]
        public string RecyclePath { get; set; }

        public DateTime UpdatedAt { get; set; }
    }
}
