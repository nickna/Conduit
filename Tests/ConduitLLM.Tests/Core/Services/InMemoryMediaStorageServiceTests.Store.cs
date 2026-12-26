using System.Text;

using ConduitLLM.Core.Models;

namespace ConduitLLM.Tests.Core.Services
{
    public partial class InMemoryMediaStorageServiceTests
    {
        #region StoreAsync Tests

        [Fact]
        public async Task StoreAsync_WithValidImageData_ShouldStoreSuccessfully()
        {
            // Arrange
            var content = new MemoryStream(Encoding.UTF8.GetBytes("fake image data"));
            var metadata = new MediaMetadata
            {
                ContentType = "image/jpeg",
                FileName = "test.jpg",
                MediaType = MediaType.Image,
                ExpiresAt = DateTime.UtcNow.AddHours(24),
                CustomMetadata = new Dictionary<string, string> { ["source"] = "test" }
            };

            // Act
            var result = await _service.StoreAsync(content, metadata);

            // Assert
            Assert.NotNull(result);
            Assert.NotNull(result.StorageKey);
            Assert.StartsWith("image/", result.StorageKey);
            Assert.EndsWith(".jpg", result.StorageKey);
            Assert.Equal(15, result.SizeBytes); // "fake image data" length
            Assert.NotNull(result.ContentHash);
            Assert.NotNull(result.Url);
            Assert.Contains("/v1/conduit/media/", result.Url);
        }

        [Fact]
        public async Task StoreAsync_WithValidVideoData_ShouldStoreSuccessfully()
        {
            // Arrange
            var content = new MemoryStream(Encoding.UTF8.GetBytes("fake video data"));
            var metadata = new MediaMetadata
            {
                ContentType = "video/mp4",
                FileName = "test.mp4",
                MediaType = MediaType.Video,
                CustomMetadata = new Dictionary<string, string> { ["duration"] = "30" }
            };

            // Act
            var result = await _service.StoreAsync(content, metadata);

            // Assert
            Assert.NotNull(result);
            Assert.StartsWith("video/", result.StorageKey);
            Assert.EndsWith(".mp4", result.StorageKey);
            Assert.Equal(15, result.SizeBytes); // "fake video data" length
        }

        [Fact]
        public async Task StoreAsync_WithEmptyContent_ShouldStoreEmptyFile()
        {
            // Arrange
            var content = new MemoryStream();
            var metadata = new MediaMetadata
            {
                ContentType = "image/png",
                FileName = "empty.png",
                MediaType = MediaType.Image
            };

            // Act
            var result = await _service.StoreAsync(content, metadata);

            // Assert
            Assert.NotNull(result);
            Assert.Equal(0, result.SizeBytes);
            Assert.NotNull(result.StorageKey);
        }

        [Fact]
        public async Task StoreAsync_WithNullMetadata_ShouldThrowException()
        {
            // Arrange
            var content = new MemoryStream(Encoding.UTF8.GetBytes("test"));

            // Act & Assert
            await Assert.ThrowsAsync<NullReferenceException>(() => _service.StoreAsync(content, null));
        }

        [Fact]
        public async Task StoreAsync_WithSameContent_ShouldPreserveHashButUseSeparateStorageKeys()
        {
            // Arrange
            var content1 = new MemoryStream(Encoding.UTF8.GetBytes("identical content"));
            var content2 = new MemoryStream(Encoding.UTF8.GetBytes("identical content"));
            var metadata = new MediaMetadata
            {
                ContentType = "image/jpeg",
                FileName = "test.jpg",
                MediaType = MediaType.Image
            };

            // Act
            var result1 = await _service.StoreAsync(content1, metadata);
            var result2 = await _service.StoreAsync(content2, metadata);

            // Assert
            Assert.NotEqual(result1.StorageKey, result2.StorageKey);
            Assert.Equal(result1.ContentHash, result2.ContentHash);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task IdenticalMedia_ForDifferentVirtualKeys_ShouldKeepMetadataAndDeletionIndependent(bool video)
        {
            var bytes = Encoding.UTF8.GetBytes("identical generated content");

            async Task<MediaStorageResult> StoreForAsync(string owner)
            {
                using var content = new MemoryStream(bytes);
                return video
                    ? await _service.StoreVideoAsync(content, new VideoMediaMetadata
                    {
                        CreatedBy = owner, FileName = $"{owner}.mp4", ContentType = "video/mp4"
                    })
                    : await _service.StoreAsync(content, new MediaMetadata
                    {
                        CreatedBy = owner, FileName = $"{owner}.png", ContentType = "image/png",
                        MediaType = MediaType.Image
                    });
            }

            var first = await StoreForAsync("101");
            var second = await StoreForAsync("102");

            Assert.NotEqual(first.StorageKey, second.StorageKey);
            Assert.NotEqual(first.Url, second.Url);
            Assert.Equal(first.ContentHash, second.ContentHash);
            Assert.Equal(video ? "101.mp4" : "101.png", (await _service.GetInfoAsync(first.StorageKey))?.FileName);
            Assert.Equal(video ? "102.mp4" : "102.png", (await _service.GetInfoAsync(second.StorageKey))?.FileName);

            Assert.True(await _service.DeleteAsync(first.StorageKey));
            Assert.Null(await _service.GetStreamAsync(first.StorageKey));
            using var remaining = await _service.GetStreamAsync(second.StorageKey);
            Assert.NotNull(remaining);
            using var copy = new MemoryStream();
            await remaining.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }

        #endregion
    }
}
