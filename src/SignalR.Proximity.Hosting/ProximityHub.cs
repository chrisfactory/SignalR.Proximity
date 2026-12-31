using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;

namespace SignalR.Proximity.Hosting
{
    /// <summary>
    /// The hub of a contract. Derive from it to know the connections, or to check the requests, and map it with MapProximity.
    /// </summary>
    /// <typeparam name="TContract">The contract type.</typeparam>
    public class ProximityHub<TContract> : Hub, IProximityHub
    {
        /// <summary>
        /// Runs a request of a client: calls a method of the contract on others, or changes the groups of the client.
        /// </summary>
        /// <param name="request">What is asked.</param>
        /// <param name="metaArgs">The arguments of the method of the contract.</param>
        /// <returns>A task that completes once the request is processed. An invalid request ends in a <see cref="HubException"/>.</returns>
        public virtual Task Interact(ProximityHubRequest request, object[] metaArgs) =>
            this.ResolveInteractAsync(request, metaArgs, ContractMethods<TContract>.ByKey, Options);

        IServiceProvider? IProximityHub.Services { get; set; }

        string IProximityHub.Contract => ContractName.Of<TContract>();

        // A transport may hide the endpoint: the rules are then those of the hub, never none.
        private protected ProximityHubOptions Options =>
            Context.GetHttpContext()?.GetEndpoint()?.Metadata.GetMetadata<ProximityHubOptions>()
            ?? ((IProximityHub)this).Services?.GetService<ProximityHubRegistry>()?.FindOptions(GetType())
            ?? ProximityHubOptions.Default;
    }
}
