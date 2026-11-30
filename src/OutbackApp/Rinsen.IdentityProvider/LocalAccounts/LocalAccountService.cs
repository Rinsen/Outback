using Microsoft.Extensions.Logging;
using OtpNet;
using Rinsen.IdentityProvider.Exceptions;
using Rinsen.Outback.Helpers;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Rinsen.IdentityProvider.LocalAccounts;

public class LocalAccountService : ILocalAccountService
{
    private readonly IIdentityAccessor _identityAccessor;
    private readonly ILocalAccountStorage _localAccountStorage;
    private readonly IdentityOptions _options;
    private readonly PasswordHashGenerator _passwordHashGenerator;
    private readonly ILogger<LocalAccountService> _log;

    private static readonly RandomNumberGenerator _cryptoRandom = RandomNumberGenerator.Create();

    public LocalAccountService(IIdentityAccessor identityAccessor,
        ILocalAccountStorage localAccountStorage,
        IdentityOptions options,
        PasswordHashGenerator passwordHashGenerator,
        ILogger<LocalAccountService> log)
    {
        _localAccountStorage = localAccountStorage;
        _identityAccessor = identityAccessor;
        _options = options;
        _passwordHashGenerator = passwordHashGenerator;
        _identityAccessor = identityAccessor;
        _log = log;
    }

    public async Task ChangePasswordAsync(string oldPassword, string newPassword)
    {
        var localAccount = await GetLocalAccountAsync(oldPassword);

        localAccount.PasswordHash = GetPasswordHash(newPassword, localAccount);

        await _localAccountStorage.UpdateAsync(localAccount);
    }

    public async Task<CreateLocalAccountResult> CreateAsync(Guid identityId, string loginId, string password)
    {
        var passwordSalt = new byte[_options.NumberOfBytesInPasswordSalt];
        _cryptoRandom.GetBytes(passwordSalt);

        // ADM-024: no longer pre-generate a TOTP secret for every account. The
        // secret is created lazily on first enable, so an account without TOTP
        // holds no secret material at all.
        var localAccount = new LocalAccount
        {
            IdentityId = identityId,
            IterationCount = _options.IterationCount,
            PasswordSalt = passwordSalt,
            LoginId = loginId
        };

        localAccount.PasswordHash = GetPasswordHash(password, localAccount);

        try
        {
            await _localAccountStorage.CreateAsync(localAccount);
        }
        catch (IdentityAlreadyExistException e)
        {
            _log.LogError(0, e, "Local account already exist");

            return CreateLocalAccountResult.AlreadyExist();
        }

        return CreateLocalAccountResult.Success(localAccount);
    }

    private byte[] GetPasswordHash(string password, LocalAccount localAccount)
    {
        return _passwordHashGenerator.GetPasswordHash(localAccount.PasswordSalt, password, localAccount.IterationCount, _options.NumberOfBytesInPasswordHash);
    }

    public async Task DeleteLocalAccountAsync(string password)
    {
        var localAccount = await GetLocalAccountAsync(password);

        if (localAccount == null)
        {
            throw new InvalidOperationException("No local account found");
        }

        await _localAccountStorage.DeleteAsync(localAccount);
    }

    private async Task<LocalAccount> GetLocalAccountAsync(string password)
    {
        var localAccount = await _localAccountStorage.GetAsync(_identityAccessor.IdentityId);

        await ValidatePassword(localAccount, password);

        return localAccount;
    }
    
    public async Task<LocalAccount> GetLocalAccountAsync(string loginId, string password)
    {
        var localAccount = await _localAccountStorage.GetAsync(loginId);

        // SEC-016: enforce lockout. A locked-out account is rejected before any
        // password verification. The KDF still runs so the response time matches a
        // normal failed attempt (consistent with SEC-015 timing uniformity).
        if (localAccount.FailedLoginCount >= _options.MaxFailedLoginSleepCount)
        {
            GetPasswordHash(password, localAccount);

            throw new AccountLockedOutException("Account locked out");
        }

        await ValidatePassword(localAccount, password);

        if (localAccount.FailedLoginCount > 0)
        {
            await SetFailedLoginCountToZero(localAccount);
        }

        return localAccount;
    }

    private Task SetFailedLoginCountToZero(LocalAccount localAccount)
    {
        localAccount.FailedLoginCount = 0;
        localAccount.Updated = DateTimeOffset.Now;
        return _localAccountStorage.UpdateFailedLoginCountAsync(localAccount);
    }

    public async Task ValidatePasswordAsync(string password)
    {
        var localAccount = await _localAccountStorage.GetAsync(_identityAccessor.IdentityId);
        await ValidatePassword(localAccount, password);
    }

    private async Task ValidatePassword(LocalAccount localAccount, string password)
    {
        if (!SecretComparer.FixedTimeEquals(localAccount.PasswordHash, GetPasswordHash(password, localAccount)))
        {
            await InvalidPassword(localAccount);
        }
    }

    private async Task InvalidPassword(LocalAccount localAccount)
    {
        localAccount.FailedLoginCount++;
        localAccount.Updated = DateTimeOffset.Now;

        _log.LogWarning("Invalid password for local account {0} with iteration count {1}", localAccount.IdentityId, localAccount.IterationCount);

        await _localAccountStorage.UpdateFailedLoginCountAsync(localAccount);

        throw new InvalidPasswordException("Invalid password");
    }

    public Task<LocalAccount> GetLocalAccountAsync(Guid identityId)
    {
        return _localAccountStorage.GetAsync(identityId);
    }

    public async Task<string> EnableTotp()
    {
        var localAccount = await _localAccountStorage.GetAsync(_identityAccessor.IdentityId);

        // ADM-024: the secret is no longer pre-generated, so create it on first
        // enable (this self-service path is the user's own 2FA and simply
        // returns the secret; the admin path enforces reveal-once).
        if (localAccount.SharedTotpSecret.Length == 0)
        {
            var secret = new byte[64];
            _cryptoRandom.GetBytes(secret);
            localAccount.SharedTotpSecret = secret;
        }

        localAccount.TwoFactorTotpEnabled = DateTimeOffset.Now;
        localAccount.TotpSecretRevealedAt = DateTimeOffset.Now;

        await _localAccountStorage.UpdateAsync(localAccount);

        return Base32Encoding.ToString(localAccount.SharedTotpSecret);
    }
}
