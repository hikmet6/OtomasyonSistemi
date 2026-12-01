namespace Otomasyon.SharedKernel;

/// <summary>The user on whose behalf the current operation runs; null for anonymous or system work.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
}
