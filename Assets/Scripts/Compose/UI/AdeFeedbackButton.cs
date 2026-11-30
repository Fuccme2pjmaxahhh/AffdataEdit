using UnityEngine;

namespace Arcade.Compose
{
    public sealed class AdeFeedbackButton : MonoBehaviour
    {
        private const string IssuesUrl = "https://github.com/anqtal/AffdataEdit/issues";
        private void Awake()
        {
            if (AdeStorage.LocalOnly) gameObject.SetActive(false);
        }

        public void OpenIssues()
        {
            if (!AdeStorage.LocalOnly) Application.OpenURL(IssuesUrl);
        }
    }
}
