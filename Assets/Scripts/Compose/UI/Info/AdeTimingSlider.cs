using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Arcade.Gameplay;

namespace Arcade.Compose.UI
{
	[RequireComponent(typeof(Slider))]
	public class AdeTimingSlider : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
	{
		public static AdeTimingSlider Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;
		private Slider timingSlider;
        private RectTransform bar;
        private Image handle;
        private bool playerMode;
        private double pulseStart;
		private bool pointerDown;
		private bool enable;
		public bool Enable
		{
			get
			{
				return enable;
			}
			set
			{
				if (!value) timingSlider.value = 0;
				timingSlider.interactable = value;
				enable = value;
			}
		}
        internal void AlignRight(float rightEdge)
        {
            // The panel tip stays visible while its right edge moves beyond the viewport.
            var inset = bar.offsetMax;
            if (Mathf.Approximately(inset.x, rightEdge)) return;
            inset.x = rightEdge;
            bar.offsetMax = inset;
        }

        internal void SetPlayerMode(bool player)
        {
            playerMode = player;
            pointerDown = false;
            pulseStart = Time.unscaledTimeAsDouble;
            Refresh();
        }

        private void Awake()
        {
            Instance = this;
            timingSlider = GetComponent<Slider>();
            bar = (RectTransform)transform;
            handle = timingSlider.handleRect.GetComponent<Image>();
        }

        private void LateUpdate() => Refresh();

        private void Refresh()
        {
            if (!Enable) return;
            var game = ArcGameplayManager.Instance;
            timingSlider.maxValue = game.ProgressLength;
            // Both modes use the display-compensated audio clock, as does the reference slider.
            if (!pointerDown) timingSlider.SetValueWithoutNotify(game.AudioTiming);
            float alpha = 1;
            if (playerMode)
            {
                const float halfCycle = .7f;
                float elapsed = game.Exporting ? game.ExportSeconds : (float)(Time.unscaledTimeAsDouble - pulseStart);
                float phase = elapsed < halfCycle ? 1 - elapsed / halfCycle
                    : 1 - Mathf.PingPong(elapsed - halfCycle, halfCycle) / halfCycle;
                float brightness = elapsed < halfCycle ? phase * phase : 1 - phase * phase;
                alpha = Mathf.Lerp(200f / 255, 1, brightness);
            }
            var color = handle.color;
            color.a = alpha;
            handle.color = color;
        }

		public void OnPointerDown(PointerEventData eventData)
		{
			pointerDown = true;
		}
		public void OnPointerUp(PointerEventData eventData)
		{
			pointerDown = false;
		}
		public void OnDrag(PointerEventData eventData)
		{
			ArcGameplayManager.Instance.AudioTiming = (int)timingSlider.value;
			ArcGameplayManager.Instance.ResetJudge();
		}
	}
}
