using HRShiftManagement.Domain.Common;

namespace HRShiftManagement.Domain.Entities;

// US 6.4 - Luot thich bai dang noi bo
public sealed class InternalPostLike : BaseEntity
{
    // Constructor cho Entity Framework Core
    private InternalPostLike() { }

    // Tao luot thich moi
    public InternalPostLike(
        Guid postId,
        Guid userId,
        DateTime createdAtUtc)
    {
        if (postId == Guid.Empty)
            throw new ArgumentException(
                "Bai dang khong hop le.");

        if (userId == Guid.Empty)
            throw new ArgumentException(
                "Nguoi dung khong hop le.");

        Id = Guid.NewGuid();

        PostId = postId;
        UserId = userId;

        CreatedAt = createdAtUtc;
        CreatedBy = userId.ToString();
    }

    // Ma bai dang duoc thich
    public Guid PostId { get; private set; }

    // Lien ket den bai dang
    public InternalPost Post { get; private set; } = null!;

    // Ma nguoi thich bai dang
    public Guid UserId { get; private set; }

    // Lien ket den nguoi dung
    public User User { get; private set; } = null!;
}
