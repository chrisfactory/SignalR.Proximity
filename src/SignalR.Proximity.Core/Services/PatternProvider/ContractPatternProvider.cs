using Microsoft.Extensions.Options;
using SignalR.Proximity.Core;
using System;
namespace SignalR.Proximity
{
    /// <summary>
    /// The default path of a hub: the name of its contract, in lower case, with what <see cref="ProximityConfigurationCore"/> adds.
    /// </summary>
    public class ContractPatternProvider : IPatternProvider
    {
        private readonly ProximityConfigurationCore _configs;
        private readonly IContractDescriptor _contractDescriptor;
        /// <summary>
        /// Initializes a new instance of the <see cref="ContractPatternProvider"/> class.
        /// </summary>
        /// <param name="configOptions">The settings of the path.</param>
        /// <param name="contractDescriptor">The contract.</param>
        public ContractPatternProvider(
            IOptions<ProximityConfigurationCore> configOptions,
            IContractDescriptor contractDescriptor)
        {
            _configs = configOptions.Value;
            _contractDescriptor = contractDescriptor;
        }
        /// <inheritdoc />
        public virtual string GetPattern()
        {
            var contractType = _contractDescriptor.ContractType;

            string urlPostFixPath = string.Empty;
            if (!string.IsNullOrWhiteSpace(_configs.PatternPostfix))
                urlPostFixPath += $".{_configs.PatternPostfix}";

            if (_configs.PatternMachineNamePostfix)
                urlPostFixPath += $".{Environment.MachineName}";


            var basePattern = string.Empty;

            if (_configs.PatternBase != null && !string.IsNullOrEmpty(_configs.PatternBase)) 
                basePattern = _configs.PatternBase.StartsWith("/") ? _configs.PatternBase : $"/{_configs.PatternBase}";
             
            return $"{basePattern}/{contractType.FullName}{urlPostFixPath}".ToLowerInvariant();
        }
    }
}
