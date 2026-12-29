#:package protobuf-net@3.4.68
#:package protobuf-net.Reflection@3.2.52
#:property PublishAot=false

// Check for grpc-003 (marked answer: d).
// Parses the question's two messages with a Protobuf parser to get the number of each field. Then it writes an order
// in the binary format with a class that has the numbers of version 1, as the client does, and reads the bytes with a
// class that has the numbers of version 2, as the service does. The values it reads decide.

using Google.Protobuf.Reflection;
using ProtoBuf;

const string marked = "d";

// The question's code, parsed as two .proto files, says which number each field has.
var code = """
// Version 1
message Order {
  int32 id = 1;
  int32 total_cents = 2;
  string note = 3;
}

// Version 2
message Order {
  int32 id = 1;
  int32 discount_cents = 2;
  string comment = 3;
  int32 total_cents = 4;
}
""";
var parts = code.Split("// Version 2");
var version1 = Parse(parts[0]);
var version2 = Parse(parts[1]);

var stream = new MemoryStream();
Serializer.Serialize(stream, new ClientOrder { Id = 7, TotalCents = 4990, Note = "gift" });
stream.Position = 0;
var read = Serializer.Deserialize<ServiceOrder>(stream);

// The classes below must have the numbers of the question's messages.
var controls = version1 == "id 1, total_cents 2, note 3" && version2 == "id 1, discount_cents 2, comment 3, total_cents 4"
    && read.Id == 7;
var observed = $"version 1 has {version1}; version 2 has {version2}; the service reads discount_cents {read.DiscountCents}, "
    + $"total_cents {read.TotalCents}, comment [{read.Comment}]";
var options = new Dictionary<string, bool>
{
    ["b"] = read is { DiscountCents: 0, TotalCents: 4990, Comment: "" },
    ["c"] = read is { DiscountCents: 4990, TotalCents: 0, Comment: "" },
    ["d"] = read is { DiscountCents: 4990, TotalCents: 0, Comment: "gift" },
    // An exception ends the check without a PASS line.
    ["a"] = false,
};
var matching = options.Where(o => controls && o.Value).Select(o => o.Key).ToArray();

if (matching is not [marked])
{
    Console.Error.WriteLine($"FAIL grpc-003: {observed}; matching options [{string.Join(", ", matching)}]; marked {marked}");
    return 1;
}

Console.WriteLine($"PASS grpc-003: {observed}; only option {marked} matches");
return 0;

static string Parse(string message)
{
    var files = new FileDescriptorSet();
    files.Add("order.proto", source: new StringReader("syntax = \"proto3\";\n" + message));
    files.Process();
    if (files.GetErrors() is { Length: > 0 } errors) throw new InvalidOperationException(errors[0].Message);
    return string.Join(", ", files.Files[0].MessageTypes[0].Fields.Select(f => $"{f.Name} {f.Number}"));
}

[ProtoContract]
class ClientOrder
{
    [ProtoMember(1)]
    public int Id { get; set; }

    [ProtoMember(2)]
    public int TotalCents { get; set; }

    [ProtoMember(3)]
    public string Note { get; set; } = "";
}

[ProtoContract]
class ServiceOrder
{
    [ProtoMember(1)]
    public int Id { get; set; }

    [ProtoMember(2)]
    public int DiscountCents { get; set; }

    [ProtoMember(3)]
    public string Comment { get; set; } = "";

    [ProtoMember(4)]
    public int TotalCents { get; set; }
}
