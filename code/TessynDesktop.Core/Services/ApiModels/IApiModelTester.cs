using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;

namespace TessynDesktop.Services.ApiModels;

/// <summary>Runs the Test of FR.34.8 on a (possibly unsaved) definition through the gateway code path. Implemented by the gateway.</summary>
/// <remarks>Created by Claude</remarks>
public interface IApiModelTester
{
	Task<ApiModelTestResult> TestAsync(ApiModelDefinition model, CancellationToken cancellationToken);
}
