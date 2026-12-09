using System.Collections.Generic;
using Rinsen.DatabaseInstaller;
using Rinsen.IdentityProvider.Outback.Entities;

namespace Rinsen.Outback.App.Installation;

/// <summary>
/// STD-001: adds Pushed Authorization Requests (RFC 9126) support to an existing
/// installation. It adds the <c>RequirePushedAuthorizationRequests</c> column to
/// the <c>OutbackClients</c> table (per-client PAR requirement) and creates the
/// <c>OutbackPushedAuthorizationRequests</c> table that stores the pushed
/// authorization requests.
/// </summary>
public class PushedAuthorizationRequestInstallation : DatabaseVersion
{
    public PushedAuthorizationRequestInstallation()
        : base(4)
    {
    }

    public override void AddDbChanges(List<IDbChange> dbChangeList)
    {
        // Per-client PAR requirement (RFC 9126): a client that requires PAR must
        // present a request_uri instead of the authorization parameters in the
        // query string. Defaults to false for existing clients.
        var outbackClientsTable = dbChangeList.AddNewTableAlteration<OutbackClient>("OutbackClients");
        outbackClientsTable.AddColumn(m => m.RequirePushedAuthorizationRequests);

        // The pushed authorization requests (RFC 9126 §2.1.1): the
        // authorization-request parameters flattened into columns (mirroring
        // OutbackCodeGrant), under a unique, single-use request_uri with a short
        // lifetime.
        var parTable = dbChangeList.AddNewTable<OutbackPushedAuthorizationRequest>();
        parTable.AddAutoIncrementColumn(m => m.Id);
        parTable.AddColumn(m => m.ClientId).ForeignKey<OutbackClient>(m => m.Id);
        parTable.AddColumn(m => m.RequestUri, 200).Unique("UX_OutbackPushedAuthorizationRequest_RequestUri");
        parTable.AddColumn(m => m.ResponseType, 200);
        parTable.AddColumn(m => m.Scope, 2000);
        parTable.AddColumn(m => m.RedirectUri, 1000);
        parTable.AddColumn(m => m.State, 1000);
        parTable.AddColumn(m => m.CodeChallenge, 1000);
        parTable.AddColumn(m => m.CodeChallengeMethod, 200);
        parTable.AddColumn(m => m.Nonce, 1000);
        parTable.AddColumn(m => m.Prompt, 200);
        parTable.AddColumn(m => m.MaxAge).Null();
        parTable.AddColumn(m => m.AcrValues, 200);
        parTable.AddColumn(m => m.Claims, 4000);
        parTable.AddColumn(m => m.ResponseMode, 200);
        parTable.AddColumn(m => m.Created);
        parTable.AddColumn(m => m.Expires);
        parTable.AddColumn(m => m.Used).Null();
    }
}
