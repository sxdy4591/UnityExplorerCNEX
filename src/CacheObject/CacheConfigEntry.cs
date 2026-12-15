// Modified by UnityExplorerCNEX from upstream (UnityExplorer 4.13.6 / UniverseLib pin 0a84d9e)
// on 2026-12-16: Chinese localization hooks/font integration. See CHANGES.md.

using UnityExplorer.CacheObject.Views;
using UnityExplorer.Config;
#if BIE5
using UnityExplorer.Cnex.Localization;
#endif

namespace UnityExplorer.CacheObject
{
    public class CacheConfigEntry : CacheObjectBase
    {
        public CacheConfigEntry(IConfigElement configElement)
        {
            this.RefConfigElement = configElement;
            this.FallbackType = configElement.ElementType;

            string displayName = configElement.Name;
            string displayDescription = configElement.Description;
#if BIE5
            displayName = Loc.T(displayName);
            displayDescription = Loc.T(displayDescription);
#endif
            this.NameLabelText = $"<color=cyan>{displayName}</color>" +
                $"\r\n<color=grey><i>{displayDescription}</i></color>";
            this.NameLabelTextRaw = string.Empty;

            configElement.OnValueChangedNotify += UpdateValueFromSource;
        }

        public IConfigElement RefConfigElement;

        public override bool ShouldAutoEvaluate => true;
        public override bool HasArguments => false;
        public override bool CanWrite => true;

        public void UpdateValueFromSource()
        {
            //if (RefConfigElement.BoxedValue.Equals(this.Value))
            //    return;

            SetValueFromSource(RefConfigElement.BoxedValue);

            if (this.CellView != null)
                this.SetDataToCell(CellView);
        }

        public override void TrySetUserValue(object value)
        {
            this.Value = value;
            RefConfigElement.BoxedValue = value;
        }

        protected override bool TryAutoEvaluateIfUnitialized(CacheObjectCell cell) => true;
    }
}
