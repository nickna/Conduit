using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Admin.Extensions
{
    public static class NotificationMappings
    {
        /// <summary>
        /// Maps a Notification entity to a NotificationDto
        /// </summary>
        /// <param name="notification">The entity to map</param>
        /// <param name="virtualKeyName">Optional virtual key name if available</param>
        /// <returns>The mapped DTO</returns>
        public static NotificationDto ToDto(this Notification notification, string? virtualKeyName = null)
        {
            if (notification == null)
            {
                throw new ArgumentNullException(nameof(notification));
            }

            return new NotificationDto
            {
                Id = notification.Id,
                VirtualKeyId = notification.VirtualKeyId,
                VirtualKeyName = virtualKeyName ?? notification.VirtualKey?.KeyName,
                ProviderId = notification.ProviderId,
                ProviderKeyCredentialId = notification.ProviderKeyCredentialId,
                Type = notification.Type,
                Severity = notification.Severity,
                Message = notification.Message,
                IsRead = notification.IsRead,
                CreatedAt = notification.CreatedAt
            };
        }

        /// <summary>
        /// Maps a CreateNotificationDto to a Notification entity
        /// </summary>
        /// <param name="dto">The DTO to map</param>
        /// <returns>The mapped entity</returns>
        public static Notification ToEntity(this CreateNotificationDto dto)
        {
            if (dto == null)
            {
                throw new ArgumentNullException(nameof(dto));
            }

            return new Notification
            {
                VirtualKeyId = dto.VirtualKeyId,
                Type = dto.Type,
                Severity = dto.Severity,
                Message = dto.Message,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            };
        }
    }
}
