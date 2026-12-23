using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    [DataContract]
    public sealed class NameValue
    {
        public NameValue()
        {
        }

        public NameValue(string name, string value)
        {
            Name = name;
            Value = value;
        }

        [DataMember(Order = 1)]
        public string Name { get; set; }

        [DataMember(Order = 2)]
        public string Value { get; set; }
    }
}
