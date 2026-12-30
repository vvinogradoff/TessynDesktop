using System.Security.Claims;
using Tessyn.Web.Accounts;
using Tessyn.Web.Auth;
using Tessyn.Web.Models;

namespace Tessyn.Web.Endpoints;

/// <summary>The Accounts page of the administrator: the list and the decisions.</summary>
/// <remarks>Created by Claude</remarks>
public static class AdminEndpoints
{
	public static void MapAdminEndpoints(this IEndpointRouteBuilder routes)
	{
		var admin = routes.MapGroup(string.Empty).RequireAuthorization().AddEndpointFilter<AdministratorFilter>();
		admin.MapGet(Constants.Paths.AdminAccounts, List);
		admin.MapPost(Constants.Paths.AdminApprove, Approve);
		admin.MapPost(Constants.Paths.AdminReject, Reject);
		admin.MapPost(Constants.Paths.AdminSuspend, Suspend);
		admin.MapPost(Constants.Paths.AdminDelete, Delete);
	}

	private static IResult List(AccountStore accounts, IAccountConnections connections)
	{
		var list = accounts.GetAll().OrderByDescending(a => a.CreatedUtc).Select(a => Describe(a, connections)).ToList();
		return Results.Json(new AdminAccountList(list));
	}

	private static IResult Approve(string id, AccountAdministration administration, AccountStore accounts, IAccountConnections connections)
	{
		return Answer(administration.Approve(id), id, accounts, connections);
	}

	private static IResult Reject(string id, AccountAdministration administration, AccountStore accounts, IAccountConnections connections)
	{
		return Answer(administration.Reject(id), id, accounts, connections);
	}

	private static IResult Suspend(string id, ClaimsPrincipal user, AccountAdministration administration, AccountStore accounts, IAccountConnections connections)
	{
		return Answer(administration.Suspend(id, user.AccountId()!), id, accounts, connections);
	}

	private static IResult Delete(string id, ClaimsPrincipal user, AccountAdministration administration)
	{
		var outcome = administration.Delete(id, user.AccountId()!);
		return outcome == AdminActionOutcome.Done ? Results.NoContent() : Refusal(outcome);
	}

	/// <summary>The account as it is after the change.</summary>
	private static IResult Answer(AdminActionOutcome outcome, string id, AccountStore accounts, IAccountConnections connections)
	{
		if (outcome != AdminActionOutcome.Done)
			return Refusal(outcome);

		return accounts.Find(id) is { } account ? Results.Json(Describe(account, connections)) : Refusal(AdminActionOutcome.NotFound);
	}

	private static IResult Refusal(AdminActionOutcome outcome)
	{
		return outcome switch
		{
			AdminActionOutcome.NotFound => ErrorResults.Error(StatusCodes.Status404NotFound, Constants.Auth.NotFoundMessage, Constants.ErrorCodes.NotFound),
			AdminActionOutcome.OwnAccount => ErrorResults.Error(StatusCodes.Status409Conflict, Constants.Auth.OwnAccountMessage, Constants.ErrorCodes.OwnAccount),
			_ => ErrorResults.Error(StatusCodes.Status409Conflict, Constants.Auth.InvalidStateMessage, Constants.ErrorCodes.InvalidState),
		};
	}

	private static AdminAccount Describe(Account account, IAccountConnections connections)
	{
		return new AdminAccount(
			account.Id,
			account.Email,
			account.Name,
			account.Status,
			account.IsAdmin,
			account.CreatedUtc,
			account.ConfirmedUtc,
			account.DecidedUtc,
			account.LastSignInUtc,
			account.LinkTokenSha256 is not null,
			connections.IsDesktopOnline(account.Id));
	}
}
