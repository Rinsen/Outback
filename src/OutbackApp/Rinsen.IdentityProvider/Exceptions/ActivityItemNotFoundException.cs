using System;

namespace Rinsen.IdentityProvider.Exceptions
{
    /// <summary>
    /// Thrown when a session or grant is not found for the requested user.
    /// This also covers the case where the item exists but belongs to a
    /// different user: the message is identical in both cases so the API
    /// does not reveal whether an item exists for another identity.
    /// </summary>
    public class ActivityItemNotFoundException : Exception
    {
        public ActivityItemNotFoundException(string? message) : base(message)
        {
        }
    }
}
