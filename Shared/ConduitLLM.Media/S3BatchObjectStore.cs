using System.Net;
using System.Runtime.CompilerServices;

using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;

namespace ConduitLLM.Media;

/// <summary>Uses a dedicated, operator-provisioned private bucket. Never issues public or signed URLs.</summary>
public sealed class S3BatchObjectStore : IBatchObjectStore, IDisposable
{
    private const string Prefix = "batch-files/";
    private readonly IAmazonS3? _client;
    private readonly string _bucket;

    public S3BatchObjectStore(S3StorageOptions options, string mediaBucket)
    {
        _bucket = options.BucketName.Trim();
        if (_bucket.Length == 0) return;
        if (string.Equals(_bucket, mediaBucket.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Batch files require a dedicated private bucket separate from media.");
        if (string.IsNullOrWhiteSpace(options.AccessKey) || string.IsNullOrWhiteSpace(options.SecretKey))
            throw new InvalidOperationException("Configure S3 credentials for private batch storage.");

        var config = new AmazonS3Config
        {
            ForcePathStyle = options.ForcePathStyle,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };
        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            config.ServiceURL = options.ServiceUrl;
            if (options.Region is { Length: > 0 } and not "auto") config.AuthenticationRegion = options.Region;
        }
        else
        {
            config.RegionEndpoint = options.Region is { Length: > 0 } and not "auto"
                ? RegionEndpoint.GetBySystemName(options.Region) : RegionEndpoint.USEast1;
        }
        _client = new AmazonS3Client(options.AccessKey, options.SecretKey, config);
    }

    public bool IsConfigured => _client != null;
    private IAmazonS3 Client => _client ?? throw new InvalidOperationException("Private batch storage is disabled.");

    public Task PutAsync(string key, Stream input, CancellationToken ct) =>
        Client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket, Key = Prefix + key, InputStream = input,
            ContentType = "application/jsonl", AutoCloseStream = false, UseChunkEncoding = false
        }, ct);

    public async Task<Stream> OpenAsync(string key, CancellationToken ct)
    {
        try
        {
            var response = await Client.GetObjectAsync(_bucket, Prefix + key, ct);
            // Disposing the returned SDK stream releases the HTTP connection.
            return response.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound && ex.ErrorCode != "NoSuchBucket")
        {
            throw new FileNotFoundException("The private batch object is no longer available.", ex);
        }
        catch (AmazonServiceException ex)
        {
            throw new IOException("Private batch storage could not open the object.", ex);
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct) =>
        Client.DeleteObjectAsync(_bucket, Prefix + key, ct);

    public async IAsyncEnumerable<string> ListOlderThanAsync(DateTime cutoff, [EnumeratorCancellation] CancellationToken ct)
    {
        string? continuation = null;
        do
        {
            var page = await Client.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = _bucket, Prefix = Prefix, ContinuationToken = continuation, MaxKeys = 500
            }, ct);
            foreach (var item in page.S3Objects ?? [])
            {
                if (item.LastModified?.ToUniversalTime() < cutoff && item.Key.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    // S3 consoles can create a zero-byte marker for the prefix itself.
                    var key = item.Key[Prefix.Length..];
                    if (!string.IsNullOrWhiteSpace(key)) yield return key;
                }
            }
            continuation = page.IsTruncated == true ? page.NextContinuationToken : null;
        } while (!string.IsNullOrEmpty(continuation));
    }

    public void Dispose() => _client?.Dispose();
}
