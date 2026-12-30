using System.Net;
using System.Net.Http.Json;
using Tessyn.Web.Accounts;
using Tessyn.Web.Models;

namespace Tessyn.Web.Tests.Support;

/// <summary>The requests of the account pages, as a browser sends them.</summary>
/// <remarks>Created by Claude</remarks>
public static class Site
{
	public const string Password = "a long enough password";

	public static Task<HttpResponseMessage> RegisterAsync(this HttpClient browser, string email, string name = "New Person", string? ip = null)
	{
		return browser.PostFromAsync(Constants.Paths.Register, new RegisterRequest(email, name), ip);
	}

	public static Task<HttpResponseMessage> ForgotAsync(this HttpClient browser, string email, string? ip = null)
	{
		return browser.PostFromAsync(Constants.Paths.Forgot, new ForgotRequest(email), ip);
	}

	public static Task<HttpResponseMessage> SetPasswordAsync(this HttpClient browser, string token, string password = Password, string? ip = null)
	{
		return browser.PostFromAsync(Constants.Paths.SetPassword, new SetPasswordRequest(token, password), ip);
	}

	public static Task<HttpResponseMessage> LoginAsync(this HttpClient browser, string email, string password = Password, string? ip = null)
	{
		return browser.PostFromAsync(Constants.Paths.Login, new LoginRequest(email, password), ip);
	}

	public static Task<HttpResponseMessage> PostFromAsync<T>(this HttpClient browser, string path, T body, string? ip)
	{
		var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
		if (ip is not null)
			request.Headers.Add(TessynWebFactory.RemoteIpHeader, ip);

		return browser.SendAsync(request);
	}

	public static async Task<string?> CodeAsync(this HttpResponseMessage response)
	{
		return (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Code;
	}

	public static async Task AssertErrorAsync(this HttpResponseMessage response, HttpStatusCode status, string code, string message)
	{
		Assert.Equal(status, response.StatusCode);
		Assert.Equal(new ErrorResponse(message, code), await response.Content.ReadFromJsonAsync<ErrorResponse>());
	}

	/// <summary>Registers and opens the mailed link, so the account waits for approval.</summary>
	public static async Task<Account> RegisterAndConfirmAsync(this TessynWebFactory factory, MailPickup mail, string email, string name = "New Person")
	{
		using var browser = factory.CreateBrowser();
		Assert.Equal(HttpStatusCode.Accepted, (await browser.RegisterAsync(email, name)).StatusCode);
		var confirm = (await mail.WaitForAsync(email, Constants.Mail.ConfirmSubject))[0];
		Assert.Equal(HttpStatusCode.OK, (await browser.SetPasswordAsync(confirm.LinkToken)).StatusCode);
		return factory.Accounts.FindByEmail(EmailAddress.TryParse(email)!)!;
	}

	/// <summary>Waits, with a deadline, for something the server does after it has answered.</summary>
	public static async Task UntilAsync(Func<bool> done, string what)
	{
		var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
		while (!done())
		{
			if (DateTime.UtcNow > until)
				throw new TimeoutException("Never happened: " + what);

			await Task.Delay(20);
		}
	}
}
