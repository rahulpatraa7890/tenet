namespace Tenet.Checks.RuleFiles;

/// <summary>The type a YAML scalar has (YAML 1.2 core schema): only a plain scalar can be anything but a string.</summary>
internal enum YamlScalarKind
{
    String,
    Null,
    Boolean,
    Integer,
    Float,
}
