using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// Corrections are learned from code diffs, so code that only names a secret (a call, a member, a parameter, a
// placeholder) must survive redaction; only a literal value is a secret.
public sealed class RedactorCodeTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Theory]
    [InlineData("const token = getToken();")]
    [InlineData("const token = await auth.getToken(user);")]
    [InlineData("token = null;")]
    [InlineData("this.token = token;")]
    [InlineData("const secret = process.env.SECRET;")]
    [InlineData("private readonly string token = string.Empty;")]
    [InlineData("def login(user, password=None):")]
    [InlineData("login(user=user, password=password)")]
    [InlineData("token = response.access_token")]
    [InlineData("password = hashPassword(input)")]
    [InlineData("var secret = Guid.NewGuid().ToString();")]
    [InlineData("token = os.environ['GITHUB_TOKEN']")]
    [InlineData("const password = req.body.password;")]
    [InlineData("user.Password = model.Password;")]
    [InlineData("var url = $\"https://user:${PASSWORD}@host/db\";")]
    [InlineData("const apiKey = new ApiKey(config);")]
    [InlineData("max_tokens = 4096")]
    public void FR15_CodeThatOnlyNamesASecret_IsKept(string line)
    {
        Assert.Equal(line, redactor.Redact(line).Value);
    }
}
