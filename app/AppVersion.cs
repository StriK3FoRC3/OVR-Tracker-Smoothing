namespace SmoothTracking;

// The ONE place to edit the app version.
// Main = main version. Change it only when the user says so.
// Dev = dev build number. Bump it by one whole step after every dev change: V1, V2, V3 ...
// Set Dev to "" for a release. Then only Main is shown.
// When Main changes, also change the number in: SmoothTracking.csproj (<Version>),
// README.md, package.py (zip name) and CMakeLists.txt (project VERSION).
public static class AppVersion
{
 public const string Main="V1.0.0";
 public const string Dev="";
 public static string Display=>Dev.Length==0?Main:Main+"-dev "+Dev;
}
