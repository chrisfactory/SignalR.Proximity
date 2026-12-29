using System;

namespace SignalR.Proximity
{
    /// <summary>
    /// Chooses the JSON form of the messages of a contract, or of every contract of an assembly.
    /// It is read by the server, by the .NET client and by the TypeScript generator, which therefore always agree.
    /// The JSON options of SignalR and of the application have no effect on contracts, and are not changed.
    /// </summary>
    [AttributeUsage(AttributeTargets.Interface | AttributeTargets.Assembly, Inherited = false, AllowMultiple = false)]
    public sealed class ProximityJsonAttribute : Attribute
    {
        /// <summary>
        /// Gets or sets the form of property names. camelCase by default.
        /// </summary>
        public ProximityJsonNaming Naming { get; set; }

        /// <summary>
        /// Gets or sets the form of enum values. Their C# name by default.
        /// </summary>
        public ProximityJsonEnums Enums { get; set; }
    }

    /// <summary>
    /// The form of property names.
    /// </summary>
    public enum ProximityJsonNaming
    {
        /// <summary>FullName is sent as "fullName".</summary>
        CamelCase = 0,
        /// <summary>FullName is sent as "FullName".</summary>
        Unchanged = 1,
    }

    /// <summary>
    /// The form of enum values.
    /// </summary>
    public enum ProximityJsonEnums
    {
        /// <summary>The C# name, as text.</summary>
        Name = 0,
        /// <summary>The underlying number.</summary>
        Number = 1,
    }
}
