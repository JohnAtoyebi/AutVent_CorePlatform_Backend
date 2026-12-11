using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Api.Services;

public interface IImageService
{
    Task<ImageUploadResult> UploadAsync(IFormFile file, long userId, ImageType imageType, CancellationToken cancellationToken = default);
    /// <summary>Uploads a picture that belongs to no business, e.g. a diagram for an Edu question.</summary>
    Task<ImageUploadResult> UploadToFolderAsync(byte[] image, string fileName, string folder, CancellationToken cancellationToken = default);
    /// <summary>Whether an address is a picture in AutVent's own image account.</summary>
    bool IsOwnImage(string url);
    Task DeleteAsync(string publicId, CancellationToken cancellationToken = default);
}

public sealed record ImageUploadResult(string Url, string PublicId);
