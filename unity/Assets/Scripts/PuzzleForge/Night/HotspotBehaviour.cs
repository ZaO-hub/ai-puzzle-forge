using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PuzzleForge.Night
{
    /// <summary>Clickable scene hotspot: hover shows a highlight and raises scale.</summary>
    public class HotspotBehaviour : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public Action onClick;
        public Image highlight;
        public Vector3 hoverScale = new Vector3(1.03f, 1.03f, 1f);

        private bool _interactable = true;

        public bool Interactable
        {
            get { return _interactable; }
            set
            {
                _interactable = value;
                if (!value)
                {
                    if (highlight != null) highlight.enabled = false;
                    transform.localScale = Vector3.one;
                }
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!_interactable) return;
            if (highlight != null) highlight.enabled = true;
            transform.localScale = hoverScale;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (highlight != null) highlight.enabled = false;
            transform.localScale = Vector3.one;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!_interactable) return;
            if (onClick != null) onClick();
        }
    }
}
