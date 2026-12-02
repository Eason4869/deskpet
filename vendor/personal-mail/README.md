# Windows mail dependencies

These assemblies are distributed from NuGet under the included MIT licenses and notices. `Build.ps1` embeds them and resolves their original assembly identities at runtime. The installer uses the same executable and needs no additional installation step.

| NuGet package | Package version | Assembly target |
| --- | --- | --- |
| `MailKit` | `5.0.0` | `net48` |
| `MimeKit.Core` | `5.0.0` | `net48` |
| `Microsoft.Bcl.AsyncInterfaces` | `10.0.0` | `net462` |
| `System.Formats.Asn1` | `10.0.0` | `net462` |
| `System.Threading.Tasks.Extensions` | `4.6.3` | `net462` |

The matching `System.Buffers` 4.6.1, `System.Memory` 4.6.3, `System.Numerics.Vectors` 4.6.1, and `System.Runtime.CompilerServices.Unsafe` 6.1.2 assemblies already in `vendor/markdown` are byte-identical to the same NuGet inputs and are reused.
