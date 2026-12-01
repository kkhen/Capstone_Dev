#if UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;

/// <summary>Keep Android's automatic Unity permission prompt behind our explanation.</summary>
public sealed class NavigationPrivacyAndroidBuild : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 1000;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string manifestPath = Path.Combine(path, "src/main/AndroidManifest.xml");
        var manifest = new XmlDocument();
        manifest.Load(manifestPath);
        XmlElement application = manifest.SelectSingleNode("/manifest/application") as XmlElement;
        if (application == null) throw new System.InvalidOperationException("Android manifest has no application element.");
        const string androidNamespace = "http://schemas.android.com/apk/res/android";
        XmlElement setting = null;
        foreach (XmlNode child in application.ChildNodes)
            if (child is XmlElement element && element.Name == "meta-data" &&
                element.GetAttribute("name", androidNamespace) == "unityplayer.SkipPermissionsDialog")
                setting = element;
        if (setting == null)
        {
            setting = manifest.CreateElement("meta-data");
            setting.SetAttribute("name", androidNamespace, "unityplayer.SkipPermissionsDialog");
            application.AppendChild(setting);
        }
        setting.SetAttribute("value", androidNamespace, "true");
        manifest.Save(manifestPath);
    }
}
#endif
