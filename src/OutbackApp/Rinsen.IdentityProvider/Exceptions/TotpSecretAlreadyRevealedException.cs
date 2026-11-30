using System;

namespace Rinsen.IdentityProvider.Exceptions
{
    // ADM-024: thrown when an admin tries to re-fetch a TOTP secret that has
    // already been revealed once. Mapped to HTTP 409 by UserExceptionFilter —
    // the caller must rotate (POST Totp/Rotate) or disable + re-enable.
    public class TotpSecretAlreadyRevealedException : Exception
    {
        public TotpSecretAlreadyRevealedException(string? message) : base(message)
        {
        }
    }
}
