#:sdk Microsoft.NET.Sdk.Web
using Microsoft.AspNetCore.Identity;

// Called only with a synthetic password and a private temporary output path.
var password = Console.ReadLine() ?? throw new InvalidOperationException();
var hash = new PasswordHasher<object>().HashPassword(new object(), password);
File.WriteAllText(args.Single(), hash);
