using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Files that only some people may see: lists of a class, receipts. They have a bucket of their own,
/// because everything in the one with photos of products is open to anybody who knows the address.
/// </summary>
public interface IPrivateFiles
{
    Task SaveAsync(string key, Stream content, CancellationToken ct = default);
    Task CopyToAsync(string key, Stream destination, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    Task EnsureBucketAsync(CancellationToken ct = default);
}

public class PrivateFiles(IMinioClient minio, IOptions<MinioSettings> settings) : IPrivateFiles
{
    private string Bucket => settings.Value.PrivateBucketName;

    public Task SaveAsync(string key, Stream content, CancellationToken ct = default) =>
        minio.PutObjectAsync(new PutObjectArgs().WithBucket(Bucket).WithObject(key).WithStreamData(content).WithObjectSize(content.Length)
            .WithContentType("application/octet-stream"), ct);

    public Task CopyToAsync(string key, Stream destination, CancellationToken ct = default) =>
        minio.GetObjectAsync(new GetObjectArgs().WithBucket(Bucket).WithObject(key).WithCallbackStream((content, token) => content.CopyToAsync(destination, token)), ct);

    public Task DeleteAsync(string key, CancellationToken ct = default) =>
        minio.RemoveObjectAsync(new RemoveObjectArgs().WithBucket(Bucket).WithObject(key), ct);

    // A new bucket is closed to everybody without the keys, so there is no policy to set
    public async Task EnsureBucketAsync(CancellationToken ct = default)
    {
        if (!await minio.BucketExistsAsync(new BucketExistsArgs().WithBucket(Bucket), ct))
            await minio.MakeBucketAsync(new MakeBucketArgs().WithBucket(Bucket), ct);
    }
}
