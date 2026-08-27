using System;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace ValorantStretch
{
    internal static class BrandAssets
    {
        private static readonly Image logoImage = LoadImage("ValorantStretch.Logo.png");
        private static readonly Icon appIcon = LoadIcon("ValorantStretch.Logo.ico");

        internal static Image LogoImage
        {
            get { return logoImage; }
        }

        internal static Icon AppIcon
        {
            get { return appIcon; }
        }

        private static Image LoadImage(string resourceName)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (stream == null) throw new InvalidOperationException("缺少品牌图片资源：" + resourceName);
                using (Image source = Image.FromStream(stream))
                    return new Bitmap(source);
            }
        }

        private static Icon LoadIcon(string resourceName)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (stream == null) throw new InvalidOperationException("缺少应用图标资源：" + resourceName);
                using (Icon source = new Icon(stream))
                    return (Icon)source.Clone();
            }
        }
    }
}
