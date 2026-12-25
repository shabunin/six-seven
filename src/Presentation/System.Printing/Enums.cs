// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// The enumerations of System.Printing as they are in the reference file of WPF.

namespace System.Printing
{
    [System.Flags]
    public enum EnumeratedPrintQueueTypes
    {
        Connections = 16,
        DirectPrinting = 2,
        EnableBidi = 2048,
        EnableDevQuery = 128,
        Fax = 16384,
        KeepPrintedJobs = 256,
        Local = 64,
        PublishedInDirectoryServices = 8192,
        PushedMachineConnection = 262144,
        PushedUserConnection = 131072,
        Queued = 1,
        RawOnly = 4096,
        Shared = 8,
        TerminalServer = 32768,
        WorkOffline = 1024,
    }

    public enum LocalPrintServerIndexedProperty
    {
        BeepEnabled = 5,
        DefaultPortThreadPriority = 2,
        DefaultPrintQueue = 12,
        DefaultSchedulerPriority = 4,
        DefaultSpoolDirectory = 0,
        EventLog = 7,
        MajorVersion = 8,
        MinorVersion = 9,
        NetPopup = 6,
        PortThreadPriority = 1,
        RestartJobOnPoolEnabled = 11,
        RestartJobOnPoolTimeout = 10,
        SchedulerPriority = 3,
    }

    public enum PrintJobPriority
    {
        Default = 1,
        Maximum = 99,
        Minimum = 1,
        None = 0,
    }

    [System.Flags]
    public enum PrintJobStatus
    {
        Blocked = 512,
        Completed = 4096,
        Deleted = 256,
        Deleting = 4,
        Error = 2,
        None = 0,
        Offline = 32,
        PaperOut = 64,
        Paused = 1,
        Printed = 128,
        Printing = 16,
        Restarted = 2048,
        Retained = 8192,
        Spooling = 8,
        UserIntervention = 1024,
    }

    public enum PrintJobType
    {
        Legacy = 2,
        None = 0,
        Xps = 1,
    }

    [System.Flags]
    public enum PrintQueueAttributes
    {
        Direct = 2,
        EnableBidi = 2048,
        EnableDevQuery = 128,
        Hidden = 32,
        KeepPrintedJobs = 256,
        None = 0,
        Published = 8192,
        Queued = 1,
        RawOnly = 4096,
        ScheduleCompletedJobsFirst = 512,
        Shared = 8,
    }

    public enum PrintQueueIndexedProperty
    {
        AveragePagesPerMinute = 9,
        Comment = 2,
        DefaultPrintTicket = 19,
        DefaultPriority = 6,
        Description = 4,
        HostingPrintServer = 15,
        Location = 3,
        Name = 0,
        NumberOfJobs = 10,
        Priority = 5,
        QueueAttributes = 11,
        QueueDriver = 12,
        QueuePort = 13,
        QueuePrintProcessor = 14,
        QueueStatus = 16,
        SeparatorFile = 17,
        ShareName = 1,
        StartTimeOfDay = 7,
        UntilTimeOfDay = 8,
        UserPrintTicket = 18,
    }

    [System.Flags]
    public enum PrintQueueStatus
    {
        Busy = 512,
        DoorOpen = 4194304,
        Error = 2,
        Initializing = 32768,
        IOActive = 256,
        ManualFeed = 32,
        None = 0,
        NotAvailable = 4096,
        NoToner = 262144,
        Offline = 128,
        OutOfMemory = 2097152,
        OutputBinFull = 2048,
        PagePunt = 524288,
        PaperJam = 8,
        PaperOut = 16,
        PaperProblem = 64,
        Paused = 1,
        PendingDeletion = 4,
        PowerSave = 16777216,
        Printing = 1024,
        Processing = 16384,
        ServerUnknown = 8388608,
        TonerLow = 131072,
        UserIntervention = 1048576,
        Waiting = 8192,
        WarmingUp = 65536,
    }

    public enum PrintQueueStringPropertyType
    {
        Comment = 1,
        Location = 0,
        ShareName = 2,
    }

    [System.Flags]
    public enum PrintServerEventLoggingTypes
    {
        LogAllPrintingEvents = 5,
        LogPrintingErrorEvents = 2,
        LogPrintingInformationEvents = 4,
        LogPrintingSuccessEvents = 1,
        LogPrintingWarningEvents = 3,
        None = 0,
    }

    public enum PrintServerIndexedProperty
    {
        BeepEnabled = 5,
        DefaultPortThreadPriority = 2,
        DefaultSchedulerPriority = 4,
        DefaultSpoolDirectory = 0,
        EventLog = 7,
        MajorVersion = 8,
        MinorVersion = 9,
        NetPopup = 6,
        PortThreadPriority = 1,
        RestartJobOnPoolEnabled = 11,
        RestartJobOnPoolTimeout = 10,
        SchedulerPriority = 3,
    }

    public enum PrintSystemDesiredAccess
    {
        AdministratePrinter = 983052,
        AdministrateServer = 983041,
        EnumerateServer = 131074,
        None = 0,
        UsePrinter = 131080,
    }

    public enum PrintSystemObjectLoadMode
    {
        LoadInitialized = 2,
        LoadUninitialized = 1,
        None = 0,
    }
}

namespace System.Windows.Xps
{
    public enum XpsDocumentNotificationLevel
    {
        None = 0,
        ReceiveNotificationDisabled = 2,
        ReceiveNotificationEnabled = 1,
    }
}
