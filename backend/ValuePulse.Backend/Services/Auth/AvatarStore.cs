using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>Stores a service account's picture (integrations and agents), checked on the bytes.</summary>
public static class AvatarStore
{
    /// <returns>null when stored; otherwise why not.</returns>
    public static async Task<string?> SetAsync(AppDbContext db, AzureBlobStorage blob, UserDB user, string? image, string container)
    {
        var (bytes, problem) = AvatarImage.Validate(image);
        if (bytes == null) return problem;
        // the file name is ours, never taken from the upload; the stored picture is re-encoded as PNG
        var fileName = $"user_{user.Id}_{Guid.NewGuid().ToString("N")[..8]}.png";
        string? uri;
        try { uri = await blob.UploadBlobFromBase64Async(Convert.ToBase64String(bytes), fileName, container); }
        catch (Exception) { uri = null; }
        if (uri == null) return "That file could not be read as a picture. Use a PNG or JPEG.";
        var previous = user.Image;
        user.Image = fileName;
        await db.SaveChangesAsync();
        if (!string.IsNullOrEmpty(previous)) blob.DeleteBlob(previous, container);
        return null;
    }

    public static async Task RemoveAsync(AppDbContext db, AzureBlobStorage blob, UserDB user, string container)
    {
        var previous = user.Image;
        user.Image = null;
        await db.SaveChangesAsync();
        if (!string.IsNullOrEmpty(previous)) blob.DeleteBlob(previous, container);
    }
}
