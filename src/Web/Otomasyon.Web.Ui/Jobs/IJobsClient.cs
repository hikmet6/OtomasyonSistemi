using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Jobs;

/// <summary>Zamanlanmış İşler (T2-14): the job types with their schedules, saving one, what a run would delete, a start by hand and the history.</summary>
public interface IJobsClient
{
    Task<ApiResult<IReadOnlyList<JobSummary>>> GetJobsAsync();

    Task<ApiResult<JobSummary>> SaveAsync(string key, SaveJobRequest request);

    /// <summary>What a run with this setting would delete now; null for a job without a setting.</summary>
    Task<ApiResult<JobPreview>> GetPreviewAsync(string key, int? setting);

    /// <summary>Starts the job with its saved setting; the answer comes at once, the end by the live signal.</summary>
    Task<ApiResult<JobRunItem>> RunAsync(string key, RunJobRequest request);

    /// <summary>The newest <paramref name="take"/> runs before <paramref name="before"/>, or the newest of all.</summary>
    Task<ApiResult<JobRunPage>> GetRunsAsync(string key, long? before, int take);
}
