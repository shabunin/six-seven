namespace System.Printing;

// Each of these says whether one bit is set.

public partial class PrintQueue
{
    public bool IsPaused => (QueueStatus & PrintQueueStatus.Paused) != 0;
    public bool IsInError => (QueueStatus & PrintQueueStatus.Error) != 0;
    public bool IsPendingDeletion => (QueueStatus & PrintQueueStatus.PendingDeletion) != 0;
    public bool IsPaperJammed => (QueueStatus & PrintQueueStatus.PaperJam) != 0;
    public bool IsOutOfPaper => (QueueStatus & PrintQueueStatus.PaperOut) != 0;
    public bool IsManualFeedRequired => (QueueStatus & PrintQueueStatus.ManualFeed) != 0;
    public bool HasPaperProblem => (QueueStatus & PrintQueueStatus.PaperProblem) != 0;
    public bool IsOffline => (QueueStatus & PrintQueueStatus.Offline) != 0;
    public bool IsIOActive => (QueueStatus & PrintQueueStatus.IOActive) != 0;
    public bool IsBusy => (QueueStatus & PrintQueueStatus.Busy) != 0;
    public bool IsPrinting => (QueueStatus & PrintQueueStatus.Printing) != 0;
    public bool IsOutputBinFull => (QueueStatus & PrintQueueStatus.OutputBinFull) != 0;
    public bool IsNotAvailable => (QueueStatus & PrintQueueStatus.NotAvailable) != 0;
    public bool IsWaiting => (QueueStatus & PrintQueueStatus.Waiting) != 0;
    public bool IsProcessing => (QueueStatus & PrintQueueStatus.Processing) != 0;
    public bool IsInitializing => (QueueStatus & PrintQueueStatus.Initializing) != 0;
    public bool IsWarmingUp => (QueueStatus & PrintQueueStatus.WarmingUp) != 0;
    public bool IsTonerLow => (QueueStatus & PrintQueueStatus.TonerLow) != 0;
    public bool PagePunt => (QueueStatus & PrintQueueStatus.PagePunt) != 0;
    public bool NeedUserIntervention => (QueueStatus & PrintQueueStatus.UserIntervention) != 0;
    public bool IsOutOfMemory => (QueueStatus & PrintQueueStatus.OutOfMemory) != 0;
    public bool IsDoorOpened => (QueueStatus & PrintQueueStatus.DoorOpen) != 0;
    public bool IsServerUnknown => (QueueStatus & PrintQueueStatus.ServerUnknown) != 0;
    public bool IsPowerSaveOn => (QueueStatus & PrintQueueStatus.PowerSave) != 0;
    public bool HasToner => (QueueStatus & PrintQueueStatus.NoToner) == 0;

    public bool IsDirect => (QueueAttributes & PrintQueueAttributes.Direct) != 0;
    public bool IsBidiEnabled => (QueueAttributes & PrintQueueAttributes.EnableBidi) != 0;
    public bool IsDevQueryEnabled => (QueueAttributes & PrintQueueAttributes.EnableDevQuery) != 0;
    public bool IsHidden => (QueueAttributes & PrintQueueAttributes.Hidden) != 0;
    public bool KeepPrintedJobs => (QueueAttributes & PrintQueueAttributes.KeepPrintedJobs) != 0;
    public bool IsPublished => (QueueAttributes & PrintQueueAttributes.Published) != 0;
    public bool IsQueued => (QueueAttributes & PrintQueueAttributes.Queued) != 0;
    public bool IsRawOnlyEnabled => (QueueAttributes & PrintQueueAttributes.RawOnly) != 0;
    public bool ScheduleCompletedJobsFirst => (QueueAttributes & PrintQueueAttributes.ScheduleCompletedJobsFirst) != 0;
    public bool IsShared => (QueueAttributes & PrintQueueAttributes.Shared) != 0;
}

public partial class PrintSystemJobInfo
{
    public bool IsBlocked => (JobStatus & PrintJobStatus.Blocked) != 0;
    public bool IsCompleted => (JobStatus & PrintJobStatus.Completed) != 0;
    public bool IsDeleted => (JobStatus & PrintJobStatus.Deleted) != 0;
    public bool IsDeleting => (JobStatus & PrintJobStatus.Deleting) != 0;
    public bool IsInError => (JobStatus & PrintJobStatus.Error) != 0;
    public bool IsOffline => (JobStatus & PrintJobStatus.Offline) != 0;
    public bool IsPaperOut => (JobStatus & PrintJobStatus.PaperOut) != 0;
    public bool IsPaused => (JobStatus & PrintJobStatus.Paused) != 0;
    public bool IsPrinted => (JobStatus & PrintJobStatus.Printed) != 0;
    public bool IsPrinting => (JobStatus & PrintJobStatus.Printing) != 0;
    public bool IsRestarted => (JobStatus & PrintJobStatus.Restarted) != 0;
    public bool IsRetained => (JobStatus & PrintJobStatus.Retained) != 0;
    public bool IsSpooling => (JobStatus & PrintJobStatus.Spooling) != 0;
    public bool IsUserInterventionRequired => (JobStatus & PrintJobStatus.UserIntervention) != 0;
}
