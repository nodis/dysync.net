using dy.net.model.dto;
using dy.net.model.entity;
using dy.net.service;
using dy.net.utils;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace dy.net.Controllers;

/// <summary>
/// 视频库管理：只看不改的体检与预览，以及需要用户确认后才执行的整理、改名、清理、恢复与下载设置。
/// </summary>
[Authorize]
[ApiController]
[Route("api/library")]
public sealed class LibraryController : ControllerBase
{
    private readonly LibraryService library;
    private readonly LibraryTaskRunner tasks;

    public LibraryController(LibraryService library, LibraryTaskRunner tasks)
    {
        this.library = library;
        this.tasks = tasks;
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        return ApiResult.Success(await library.GetOverviewAsync());
    }

    [HttpGet("author-renames")]
    public async Task<IActionResult> AuthorRenames()
    {
        return ApiResult.Success(await library.GetAuthorRenamesAsync());
    }

    /// <summary>
    /// 应用作者改名：回写作品记录与关注列表的作者名，并把该作者的目录按新名字整理。
    /// </summary>
    [HttpPost("author-renames/apply")]
    public async Task<IActionResult> ApplyAuthorRename([FromBody] LibraryAuthorApplyRequest request)
    {
        try
        {
            return ApiResult.Success(await library.ApplyAuthorRenameAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    /// <summary>
    /// 生成存储结构或文件名的调整清单，只读，不改文件与数据库。
    /// </summary>
    [HttpPost("plan")]
    public async Task<IActionResult> Plan([FromBody] LibraryPlanRequest request)
    {
        try
        {
            return ApiResult.Success(await library.BuildPlanAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    /// <summary>
    /// 执行调整清单：搬目录、改文件名、同步数据库路径并写操作日志。
    /// </summary>
    [HttpPost("apply")]
    public async Task<IActionResult> Apply([FromBody] LibraryPlanRequest request)
    {
        try
        {
            return ApiResult.Success(await library.ApplyPlanAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    /// <summary>
    /// 按批次号回滚一次结构整理。
    /// </summary>
    [HttpPost("rollback")]
    public async Task<IActionResult> Rollback([FromBody] LibraryRollbackRequest request)
    {
        try
        {
            return ApiResult.Success(await library.RollbackAsync(request?.BatchId));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    /// <summary>
    /// 同步扫描重复：同一作品 ID 多条记录，以及不同作品但文件内容完全一致（SHA-256）。
    /// </summary>
    [HttpPost("duplicates/scan")]
    public async Task<IActionResult> ScanDuplicates()
    {
        return ApiResult.Success(await library.ScanDuplicatesAsync());
    }

    /// <summary>
    /// 清理重复：把选中删除的作品目录移入回收目录，删除记录并登记抑制，避免重新下载。
    /// </summary>
    [HttpPost("duplicates/clean")]
    public async Task<IActionResult> CleanDuplicates([FromBody] LibraryCleanRequest request)
    {
        try
        {
            return ApiResult.Success(await library.CleanDuplicatesAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    #region 下载设置

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        return ApiResult.Success(await library.GetSettingAsync());
    }

    [HttpPost("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] LibrarySettingDto request)
    {
        try
        {
            return ApiResult.Success(await library.SaveSettingAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    #endregion

    #region 缺失文件与批量管理

    [HttpGet("missing/scan")]
    public async Task<IActionResult> ScanMissing()
    {
        return ApiResult.Success(await library.ScanMissingAsync());
    }

    [HttpPost("videos/query")]
    public async Task<IActionResult> QueryVideos([FromBody] LibraryVideoQueryRequest request)
    {
        return ApiResult.Success(await library.QueryVideosAsync(request));
    }

    #endregion

    #region 回收站

    [HttpGet("recycle")]
    public async Task<IActionResult> GetRecycle([FromQuery] string batchId = null, [FromQuery] bool includeRestored = false)
    {
        return ApiResult.Success(await library.GetRecycleAsync(batchId, includeRestored));
    }

    [HttpPost("recycle/restore")]
    public async Task<IActionResult> Restore([FromBody] LibraryRecycleRestoreRequest request)
    {
        try
        {
            return ApiResult.Success(await library.RestoreAsync(request));
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    [HttpPost("recycle/auto-match")]
    public async Task<IActionResult> AutoMatchRestore()
    {
        return ApiResult.Success(await library.AutoMatchRestoreAsync());
    }

    #endregion

    #region 关注备注名

    [HttpGet("follow-remarks")]
    public async Task<IActionResult> GetFollowRemarks([FromQuery] string mySelfId = null)
    {
        return ApiResult.Success(await library.GetFollowRemarksAsync(mySelfId));
    }

    [HttpPost("follow-remarks/set")]
    public async Task<IActionResult> SetFollowRemark([FromBody] FollowRemarkSetRequest request)
    {
        try
        {
            await library.SetFollowRemarkAsync(request);
            return ApiResult.Success(true);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    #endregion

    #region 后台任务

    [HttpPost("tasks/migrate")]
    public async Task<IActionResult> StartMigrate()
    {
        try
        {
            var setting = await library.GetSettingEntityAsync();
            if (!setting.UnifiedRootEnabled)
            {
                throw new ArgumentException("尚未启用统一下载根，请先在“下载设置”里启用并保存");
            }

            if (!LibraryFileOps.ValidateWritable(setting.UnifiedRootPath, out var error))
            {
                throw new ArgumentException(error);
            }

            var task = await tasks.StartAsync("migrate", "历史文件迁移", (service, progress) => service.MigrateUnifiedAsync(progress));
            return ApiResult.Success(task);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    [HttpPost("tasks/scan-duplicates")]
    public async Task<IActionResult> StartScanDuplicates([FromBody] LibraryTaskStartRequest request = null)
    {
        var includePerceptual = request?.IncludePerceptual ?? true;
        var title = includePerceptual ? "重复扫描（含画面相似判定）" : "重复扫描（作品 ID + 文件哈希）";
        var task = await tasks.StartAsync("duplicate_scan", title,
            async (service, progress) =>
            {
                var result = await service.ScanDuplicatesCoreAsync(includePerceptual, progress);
                return Newtonsoft.Json.JsonConvert.SerializeObject(result);
            });
        return ApiResult.Success(task);
    }

    [HttpPost("tasks/clean-missing")]
    public async Task<IActionResult> StartCleanMissing([FromBody] LibraryCleanMissingRequest request)
    {
        try
        {
            var scan = await library.ScanMissingAsync();
            if (scan.Blocked)
            {
                throw new ArgumentException(scan.BlockReason);
            }

            var title = "缺失记录清理";
            var task = await tasks.StartAsync("clean_missing", title, (service, progress) => service.CleanMissingAsync(request, progress));
            return ApiResult.Success(task);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    [HttpPost("tasks/batch-delete")]
    public async Task<IActionResult> StartBatchDelete([FromBody] LibraryBatchDeleteRequest request)
    {
        try
        {
            var ids = request?.VideoIds ?? new List<string>();
            if (ids.Count == 0)
            {
                throw new ArgumentException("没有选择要删除的作品");
            }

            var task = await tasks.StartAsync("batch_delete", "批量删除作品", (service, progress) => service.BatchDeleteAsync(ids, progress));
            return ApiResult.Success(task);
        }
        catch (ArgumentException ex)
        {
            return ApiResult.Fail<object>(ex.Message);
        }
    }

    [HttpGet("tasks/unacked")]
    public async Task<IActionResult> UnackedTasks()
    {
        return ApiResult.Success(await tasks.GetUnackedFinishedAsync());
    }

    [HttpGet("tasks/{id}")]
    public async Task<IActionResult> GetTask(string id)
    {
        var task = await tasks.GetAsync(id);
        if (task == null)
        {
            return ApiResult.Fail<object>("任务不存在");
        }

        return ApiResult.Success(task);
    }

    [HttpGet("tasks")]
    public async Task<IActionResult> RecentTasks([FromQuery] int take = 10)
    {
        return ApiResult.Success(await tasks.GetRecentAsync(take));
    }

    [HttpPost("tasks/{id}/ack")]
    public async Task<IActionResult> AckTask(string id)
    {
        await tasks.AckAsync(id);
        return ApiResult.Success(true);
    }

    #endregion
}
