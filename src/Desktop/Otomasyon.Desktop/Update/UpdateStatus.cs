namespace Otomasyon.Desktop.Update;

/// <summary>How far an update got, or why there is none. Each has its sentence in <see cref="UpdateTexts"/>.</summary>
internal enum UpdateState
{
    NotChecked,

    /// <summary>A copy that was not installed, or was built without our key.</summary>
    NeverUpdates,

    /// <summary>The server has the version that runs here.</summary>
    UpToDate,

    /// <summary>The server has no package.</summary>
    NothingOffered,

    Downloading,

    /// <summary>The package is on this computer; a restart puts it in place.</summary>
    Ready,

    /// <summary>The server did not answer, or broke off.</summary>
    NotReached,

    NoRoomOnDisk,

    /// <summary>Something else went wrong on this computer. The log says what.</summary>
    Failed,

    // Refused, whatever the server says.
    NotEncrypted,
    NoSignature,
    WrongSignature,
    Unreadable,
    NoChecksum,
    ForeignAddress,
    ForeignProgram,
    DamagedPackage,
}

/// <param name="Version">The server's version, while it is downloaded and once it is ready.</param>
/// <param name="Percent">How much of it is here, while it is downloaded.</param>
internal sealed record UpdateStatus(UpdateState State, string? Version = null, int Percent = 0);

/// <summary>An update goes no further; <paramref name="state"/> says why.</summary>
internal sealed class UpdateStoppedException(UpdateState state) : Exception($"The update was stopped: {state}.")
{
    public UpdateState State { get; } = state;
}
