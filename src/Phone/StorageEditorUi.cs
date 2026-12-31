// File: src/Phone/StorageEditorUi.cs
// Purpose: Scrollable per-item storage editor UI with foldable category sections
// Author: GTx

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
#if IL2CPP
using Il2CppScheduleOne;
using Il2CppScheduleOne.Core.Items.Framework;
using Il2CppScheduleOne.Storage;
using Il2CppScheduleOne.UI.Phone;
using S1TmpFontAsset = Il2CppTMPro.TMP_FontAsset;
using S1TmpTextComponent = Il2CppTMPro.TextMeshProUGUI;
using S1TmpTextAlignment = Il2CppTMPro.TextAlignmentOptions;
using S1StorageEntity = Il2CppScheduleOne.Storage.StorageEntity;
using S1UnityAction = System.Action;
#elif MONO
using ScheduleOne;
using ScheduleOne.Core.Items.Framework;
using ScheduleOne.Storage;
using ScheduleOne.UI.Phone;
using S1TmpFontAsset = TMPro.TMP_FontAsset;
using S1TmpTextComponent = TMPro.TextMeshProUGUI;
using S1TmpTextAlignment = TMPro.TextAlignmentOptions;
using S1StorageEntity = ScheduleOne.Storage.StorageEntity;
using S1UnityAction = UnityEngine.Events.UnityAction;
#endif

namespace S1StorageCustomization.Phone
{
	/// <summary>
	/// Builds and manages the scrollable storage editor UI: category sections (foldable),
	/// per-item rows with three steppers (Total Cells, Cells Per Row, Row Count) + reset button.
	/// Mirrors StackEditorUi but with three linked values (product model: Total = CellsPerRow * RowCount).
	/// </summary>
	public sealed class StorageEditorUi
	{
		/// <summary>
		/// Name of the scroll view GameObject.
		/// </summary>
		private const string ScrollViewName = "S1Storage_ScrollView";

		/// <summary>
		/// Name of the content root inside the scroll view.
		/// </summary>
		private const string ScrollContentName = "S1Storage_ScrollContent";

		/// <summary>
		/// Prefix for category section GameObjects.
		/// </summary>
		private const string CategorySectionPrefix = "S1Storage_Category_";

		/// <summary>
		/// Prefix for item row GameObjects.
		/// </summary>
		private const string ItemRowPrefix = "S1Storage_Item_";

		/// <summary>
		/// Height of a category header row.
		/// </summary>
		private const float CategoryHeaderHeight = 40f;

		/// <summary>
		/// Height of an item row.
		/// </summary>
		private const float ItemRowHeight = 120f;

		/// <summary>
		/// Vertical spacing between sections/rows.
		/// </summary>
		private const float VerticalSpacing = 8f;

		/// <summary>
		/// The layer of the parent transform the UI was built under; every generated GameObject is
		/// assigned this layer so the game's UI camera culls/renders it like the game's own UI
		/// (the StackEditorUi pattern).
		/// </summary>
		private int _parentLayer;

		/// <summary>
		/// The root transform the UI was built under (the panel's content root).
		/// </summary>
		private Transform? _root;

		/// <summary>
		/// The scroll view's content rect transform.
		/// </summary>
		private RectTransform? _scrollContent;

		/// <summary>
		/// The text component kind used for all built text.
		/// </summary>
		private PhoneLabelTextKind _labelKind;

		/// <summary>
		/// Legacy font for text components (when using Legacy kind).
		/// </summary>
		private Font? _legacyFont;

		/// <summary>
		/// TMP font asset for text components (when using TextMeshPro kind).
		/// </summary>
		private S1TmpFontAsset? _tmpFont;

		/// <summary>
		/// Cached category sections: category -> (header button, content root, isExpanded).
		/// </summary>
		private readonly Dictionary<EItemCategory, (GameObject Header, GameObject Content, bool Expanded)> _categorySections
			= new Dictionary<EItemCategory, (GameObject, GameObject, bool)>();

		/// <summary>
		/// Cached item rows: itemId -> (row GameObject, total stepper, cellsPerRow stepper, rowCount stepper, reset button).
		/// </summary>
		private readonly Dictionary<string, (GameObject Row, Stepper TotalStepper, Stepper CellsPerRowStepper, Stepper RowCountStepper, Button ResetButton)> _itemRows
			= new Dictionary<string, (GameObject, Stepper, Stepper, Stepper, Button)>();

		/// <summary>
		/// Cache of delegate values wired to UI events. Under IL2CPP the generated UnityAction
		/// wrapper (and its managed target) must stay rooted for as long as the listener is
		/// registered; caching them here (cleared in <see cref="Destroy"/>) mirrors the
		/// StackEditorUi pattern. Under Mono this is harmless belt-and-braces.
		/// </summary>
		private readonly List<S1UnityAction?> _delegateCache = new List<S1UnityAction?>();

		/// <summary>
		/// The first selectable in the UI (for gamepad focus on open).
		/// </summary>
		public UISelectable? FirstSelectable { get; private set; }

		/// <summary>
		/// The UIPanel this editor is attached to (for gamepad navigation).
		/// </summary>
		private UIPanel? _attachedPanel;

		/// <summary>
		/// Builds the complete editor UI under the given parent.
		/// </summary>
		/// <param name="parent">The content root transform (child of the app panel).</param>
		/// <param name="labelKind">Text component kind to use.</param>
		/// <param name="legacyFont">Legacy font (if labelKind is Legacy).</param>
		/// <param name="tmpFont">TMP font asset (if labelKind is TextMeshPro).</param>
		public void Build(Transform parent, PhoneLabelTextKind labelKind, Font? legacyFont, S1TmpFontAsset? tmpFont)
		{
			_root = parent;
			_labelKind = labelKind;
			_legacyFont = legacyFont;
			_tmpFont = tmpFont;
			_parentLayer = parent.gameObject.layer;

			// Clear any existing children
			for (int i = parent.childCount - 1; i >= 0; i--)
				Object.Destroy(parent.GetChild(i).gameObject);

			// Scroll View
			var scrollView = new GameObject(ScrollViewName);
			scrollView.layer = _parentLayer;
			scrollView.transform.SetParent(parent, false);
			var scrollViewRect = scrollView.AddComponent<RectTransform>();
			scrollViewRect.anchorMin = Vector2.zero;
			scrollViewRect.anchorMax = Vector2.one;
			scrollViewRect.offsetMin = Vector2.zero;
			scrollViewRect.offsetMax = Vector2.zero;

			var scrollRect = scrollView.AddComponent<ScrollRect>();
			scrollRect.horizontal = false;
			scrollRect.vertical = true;
			scrollRect.movementType = ScrollRect.MovementType.Clamped;
			scrollRect.elasticity = 0.1f;
			scrollRect.inertia = true;
			scrollRect.decelerationRate = 0.135f;
			scrollRect.scrollSensitivity = 30f;

			// Viewport
			var viewport = new GameObject("Viewport");
			viewport.layer = _parentLayer;
			viewport.transform.SetParent(scrollView.transform, false);
			var viewportRect = viewport.AddComponent<RectTransform>();
			viewportRect.anchorMin = Vector2.zero;
			viewportRect.anchorMax = Vector2.one;
			viewportRect.offsetMin = Vector2.zero;
			viewportRect.offsetMax = Vector2.zero;
			// RectMask2D, not Mask (the Stack mod pattern): Mask clips via the stencil buffer,
			// which the game's phone canvas evidently does not provide — a stencil Mask left
			// every child of the viewport invisible (black screen + scrollbar only). RectMask2D
			// clips geometrically and needs no stencil.
			viewport.AddComponent<RectMask2D>();
			scrollRect.viewport = viewportRect;

			// Scroll Content
			var scrollContent = new GameObject(ScrollContentName);
			scrollContent.layer = _parentLayer;
			scrollContent.transform.SetParent(viewport.transform, false);
			_scrollContent = scrollContent.AddComponent<RectTransform>();
			_scrollContent.anchorMin = new Vector2(0f, 1f);
			_scrollContent.anchorMax = new Vector2(1f, 1f);
			_scrollContent.pivot = new Vector2(0.5f, 1f);
			_scrollContent.anchoredPosition = Vector2.zero;
			_scrollContent.sizeDelta = new Vector2(0f, 0f); // Will grow as content is added
			scrollRect.content = _scrollContent;

			// Vertical Layout Group on content
			var layoutGroup = scrollContent.AddComponent<VerticalLayoutGroup>();
			layoutGroup.spacing = VerticalSpacing;
			layoutGroup.padding = new RectOffset(10, 10, 10, 10);
			layoutGroup.childAlignment = TextAnchor.UpperCenter;
			layoutGroup.childControlWidth = true;
			layoutGroup.childControlHeight = true;
			layoutGroup.childForceExpandWidth = true;
			layoutGroup.childForceExpandHeight = false;

			// Content Size Fitter
			var fitter = scrollContent.AddComponent<ContentSizeFitter>();
			fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			// Scrollbar (optional, vertical only)
			var scrollbarObj = new GameObject("Scrollbar Vertical");
			scrollbarObj.layer = _parentLayer;
			scrollbarObj.transform.SetParent(scrollView.transform, false);
			var scrollbarRect = scrollbarObj.AddComponent<RectTransform>();
			scrollbarRect.anchorMin = new Vector2(1f, 0f);
			scrollbarRect.anchorMax = new Vector2(1f, 1f);
			scrollbarRect.pivot = new Vector2(0f, 0.5f);
			scrollbarRect.anchoredPosition = new Vector2(-5f, 0f);
			scrollbarRect.sizeDelta = new Vector2(20f, 0f);
			var scrollbarImage = scrollbarObj.AddComponent<Image>();
			scrollbarImage.color = new Color(0f, 0f, 0f, 0.3f);
			var scrollbar = scrollbarObj.AddComponent<Scrollbar>();
			scrollbar.direction = Scrollbar.Direction.BottomToTop;
			var slidingArea = new GameObject("Sliding Area");
			slidingArea.layer = _parentLayer;
			slidingArea.transform.SetParent(scrollbarObj.transform, false);
			var slidingAreaRect = slidingArea.AddComponent<RectTransform>();
			slidingAreaRect.anchorMin = Vector2.zero;
			slidingAreaRect.anchorMax = Vector2.one;
			slidingAreaRect.offsetMin = new Vector2(0f, 10f);
			slidingAreaRect.offsetMax = new Vector2(0f, -10f);
			var handle = new GameObject("Handle");
			handle.layer = _parentLayer;
			handle.transform.SetParent(slidingArea.transform, false);
			var handleRect = handle.AddComponent<RectTransform>();
			handleRect.anchorMin = Vector2.zero;
			handleRect.anchorMax = Vector2.one;
			handleRect.sizeDelta = Vector2.zero;
			var handleImage = handle.AddComponent<Image>();
			handleImage.color = new Color(1f, 1f, 1f, 0.5f);
			scrollbar.handleRect = handleRect;
			scrollbar.targetGraphic = handleImage;
			scrollRect.verticalScrollbar = scrollbar;
			scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
			scrollRect.verticalScrollbarSpacing = 3f;

			// Build category sections from catalog
			BuildCategorySections();

			// Find first selectable for gamepad focus
			FirstSelectable = FindFirstSelectable(_scrollContent);

			MelonLogger.Msg("S1StorageCustomization: Storage editor UI built.");
		}

		/// <summary>
		/// Attaches the editor's selectables to a UIPanel for gamepad navigation.
		/// </summary>
		public void AttachToScreen(UIScreen? screen)
		{
			if (screen != null)
			{
				_attachedPanel = screen.GetComponent<UIPanel>();
				if (_attachedPanel != null && FirstSelectable != null)
				{
					_attachedPanel.AddSelectable(FirstSelectable);
				}
			}
		}

		/// <summary>
		/// Builds category sections from the current catalog.
		/// </summary>
		private void BuildCategorySections()
		{
			if (_scrollContent == null) return;

			var catalog = Config.StorageConfigManager.CatalogEntries;
			if (catalog.Count == 0)
			{
				// Empty state message
				var emptyText = CreateText("No storage items discovered.", 16, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
				var emptyObj = emptyText.gameObject;
				emptyObj.transform.SetParent(_scrollContent, false);
				var emptyRect = emptyObj.GetComponent<RectTransform>();
				emptyRect.sizeDelta = new Vector2(0f, 100f);
				return;
			}

			// Group by category
			var byCategory = new Dictionary<EItemCategory, List<Config.StorageConfigManager.CatalogEntry>>();
			foreach (var entry in catalog)
			{
				if (!byCategory.ContainsKey(entry.Category))
					byCategory[entry.Category] = new List<Config.StorageConfigManager.CatalogEntry>();
				byCategory[entry.Category].Add(entry);
			}

			// Sort categories by enum value for consistent ordering
			var sortedCategories = byCategory.Keys.OrderBy(c => (int)c).ToList();

			foreach (var category in sortedCategories)
			{
				var items = byCategory[category];
				CreateCategorySection(category, items);
			}
		}

		/// <summary>
		/// Creates a foldable category section.
		/// </summary>
		private void CreateCategorySection(EItemCategory category, List<Config.StorageConfigManager.CatalogEntry> items)
		{
			if (_scrollContent == null) return;

			// Section root
			var section = new GameObject($"{CategorySectionPrefix}{category}");
			section.layer = _parentLayer;
			section.transform.SetParent(_scrollContent, false);
			var sectionRect = section.AddComponent<RectTransform>();
			sectionRect.sizeDelta = new Vector2(0f, CategoryHeaderHeight); // Initial height, grows with content

			var sectionLayout = section.AddComponent<VerticalLayoutGroup>();
			sectionLayout.spacing = 4f;
			sectionLayout.padding = new RectOffset(0, 0, 0, 0);
			sectionLayout.childAlignment = TextAnchor.UpperCenter;
			sectionLayout.childControlWidth = true;
			sectionLayout.childControlHeight = true;
			sectionLayout.childForceExpandWidth = true;
			sectionLayout.childForceExpandHeight = false;

			var sectionFitter = section.AddComponent<ContentSizeFitter>();
			sectionFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			// Header button (foldable)
			var header = new GameObject("Header");
			header.layer = _parentLayer;
			header.transform.SetParent(section.transform, false);
			var headerRect = header.AddComponent<RectTransform>();
			headerRect.sizeDelta = new Vector2(0f, CategoryHeaderHeight);

			var headerButton = header.AddComponent<Button>();
			var headerImage = header.AddComponent<Image>();
			headerImage.color = new Color(0.15f, 0.15f, 0.2f, 1f);
			headerImage.raycastTarget = true;

			// Header text
			var headerText = CreateText(category.ToString(), 18, TextAnchor.MiddleLeft, S1TmpTextAlignment.Left);
			headerText.transform.SetParent(header.transform, false);
			var headerTextRect = (RectTransform)headerText.transform;
			headerTextRect.anchorMin = new Vector2(0f, 0f);
			headerTextRect.anchorMax = new Vector2(1f, 1f);
			headerTextRect.offsetMin = new Vector2(15f, 0f);
			headerTextRect.offsetMax = new Vector2(-50f, 0f);

			// Expand/collapse arrow
			var arrow = new GameObject("Arrow");
			arrow.layer = _parentLayer;
			arrow.transform.SetParent(header.transform, false);
			var arrowRect = arrow.AddComponent<RectTransform>();
			arrowRect.anchorMin = new Vector2(1f, 0.5f);
			arrowRect.anchorMax = new Vector2(1f, 0.5f);
			arrowRect.pivot = new Vector2(1f, 0.5f);
			arrowRect.anchoredPosition = new Vector2(-15f, 0f);
			arrowRect.sizeDelta = new Vector2(30f, 30f);
			var arrowText = CreateText("▼", 16, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			arrowText.transform.SetParent(arrow.transform, false);
			var arrowTextRect = (RectTransform)arrowText.transform;
			arrowTextRect.anchorMin = Vector2.zero;
			arrowTextRect.anchorMax = Vector2.one;
			arrowTextRect.offsetMin = Vector2.zero;
			arrowTextRect.offsetMax = Vector2.zero;

			// Content root (initially hidden)
			var content = new GameObject("Content");
			content.layer = _parentLayer;
			content.transform.SetParent(section.transform, false);
			var contentRect = content.AddComponent<RectTransform>();
			var contentLayout = content.AddComponent<VerticalLayoutGroup>();
			contentLayout.spacing = 4f;
			contentLayout.padding = new RectOffset(10, 10, 4, 4);
			contentLayout.childAlignment = TextAnchor.UpperCenter;
			contentLayout.childControlWidth = true;
			contentLayout.childControlHeight = true;
			contentLayout.childForceExpandWidth = true;
			contentLayout.childForceExpandHeight = false;
			var contentFitter = content.AddComponent<ContentSizeFitter>();
			contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			// Initially expanded
			bool isExpanded = true;
			content.SetActive(isExpanded);
			SetText(arrowText, isExpanded ? "▼" : "▶");

			// Toggle on header click
			S1UnityAction? toggleHandler = null;
			toggleHandler = () =>
			{
				isExpanded = !isExpanded;
				content.SetActive(isExpanded);
				SetText(arrowText, isExpanded ? "▼" : "▶");
				LayoutRebuilder.ForceRebuildLayoutImmediate(_scrollContent);
			};
			_delegateCache.Add(toggleHandler);
			headerButton.onClick.AddListener(toggleHandler);

			// Create item rows
			foreach (var item in items)
			{
				CreateItemRow(content.transform, item);
			}

			_categorySections[category] = (header, content, isExpanded);
		}

		/// <summary>
		/// Creates a single item row with three steppers and a reset button.
		/// </summary>
		private void CreateItemRow(Transform parent, Config.StorageConfigManager.CatalogEntry entry)
		{
			var row = new GameObject($"{ItemRowPrefix}{entry.ItemId}");
			row.layer = _parentLayer;
			row.transform.SetParent(parent, false);
			var rowRect = row.AddComponent<RectTransform>();
			rowRect.sizeDelta = new Vector2(0f, ItemRowHeight);

			var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
			rowLayout.spacing = 8f;
			rowLayout.padding = new RectOffset(8, 8, 8, 8);
			rowLayout.childAlignment = TextAnchor.MiddleLeft;
			rowLayout.childControlWidth = true;
			rowLayout.childControlHeight = true;
			rowLayout.childForceExpandWidth = true;
			rowLayout.childForceExpandHeight = false;

			var rowFitter = row.AddComponent<ContentSizeFitter>();
			rowFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
			rowFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			var rowImage = row.AddComponent<Image>();
			rowImage.color = new Color(0.1f, 0.1f, 0.15f, 0.8f);
			rowImage.raycastTarget = false;

			// Item name label (left side, fixed width)
			var nameLabel = CreateText(entry.ItemName, 14, TextAnchor.MiddleLeft, S1TmpTextAlignment.Left);
			nameLabel.transform.SetParent(row.transform, false);
			var nameRect = (RectTransform)nameLabel.transform;
			nameRect.sizeDelta = new Vector2(180f, 0f);
			LayoutElement nameLayout = nameLabel.gameObject.AddComponent<LayoutElement>();
			nameLayout.preferredWidth = 180f;
			nameLayout.minWidth = 150f;
			nameLayout.flexibleWidth = 0f;

			// Spacer to push steppers to the right
			var spacer = new GameObject("Spacer");
			spacer.layer = _parentLayer;
			spacer.transform.SetParent(row.transform, false);
			var spacerLayout = spacer.AddComponent<LayoutElement>();
			spacerLayout.flexibleWidth = 1f;

			// Get current config (custom or default)
			var config = Config.StorageConfigManager.GetStorageConfig(entry.ItemId, 
				Config.StorageConfigManager.TryGetGameDefault(entry.ItemId, out var def) ? def : new Config.StorageConfigEntry(5, 5, 1));
			bool hasCustom = Config.StorageConfigManager.CustomStorageConfigs.ContainsKey(entry.ItemId);

			// Stepper: Total Cells
			var totalStepper = CreateStepper(row.transform, "Total", config.TotalCells, 1, S1StorageEntity.MAX_SLOTS,
				(v) => OnTotalChanged(entry.ItemId, v, config.CellsPerRow, config.RowCount),
				hasCustom);

			// Stepper: Cells Per Row (maps to the game's DisplayRowCount = grid columns; game range 1-5)
			var cellsPerRowStepper = CreateStepper(row.transform, "Cols", config.CellsPerRow, 1, Config.StorageConfigManager.MaxCellsPerRow,
				(v) => OnCellsPerRowChanged(entry.ItemId, v, config.TotalCells, config.RowCount),
				hasCustom);

			// Stepper: Row Count
			var rowCountStepper = CreateStepper(row.transform, "Rows", config.RowCount, 1, 5,
				(v) => OnRowCountChanged(entry.ItemId, v, config.TotalCells, config.CellsPerRow),
				hasCustom);

			// Reset button
			var resetButton = CreateResetButton(row.transform, entry.ItemId, hasCustom);

			// Cache for refresh
			_itemRows[entry.ItemId] = (row, totalStepper, cellsPerRowStepper, rowCountStepper, resetButton);

			// Set first selectable if not set
			if (FirstSelectable == null)
				FirstSelectable = totalStepper.DecrementButton?.GetComponent<UISelectable>() ?? totalStepper.IncrementButton?.GetComponent<UISelectable>();
		}

		/// <summary>
		/// Creates a stepper control (label + decrement button + value text + increment button).
		/// </summary>
		private Stepper CreateStepper(Transform parent, string label, int initialValue, int min, int max, Action<int> onValueChanged, bool highlight)
		{
			var stepperObj = new GameObject($"Stepper_{label}");
			stepperObj.layer = _parentLayer;
			stepperObj.transform.SetParent(parent, false);

			var layout = stepperObj.AddComponent<HorizontalLayoutGroup>();
			layout.spacing = 4f;
			layout.padding = new RectOffset(4, 4, 4, 4);
			layout.childAlignment = TextAnchor.MiddleCenter;
			layout.childControlWidth = false;
			layout.childControlHeight = true;
			layout.childForceExpandWidth = false;
			layout.childForceExpandHeight = false;

			var stepper = new Stepper();

			// Label
			var labelText = CreateText(label, 12, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			labelText.transform.SetParent(stepperObj.transform, false);
			var labelLayout = labelText.gameObject.AddComponent<LayoutElement>();
			labelLayout.preferredWidth = 40f;
			labelLayout.minWidth = 35f;

			// Decrement button
			S1UnityAction? decHandler = null;
			decHandler = () => onValueChanged(Math.Max(min, stepper.Value - 1));
			var decBtn = CreateButton("-", 18, decHandler);
			decBtn.transform.SetParent(stepperObj.transform, false);
			var decLayout = decBtn.gameObject.AddComponent<LayoutElement>();
			decLayout.preferredWidth = 36f;
			decLayout.minWidth = 36f;
			decLayout.preferredHeight = 36f;
			stepper.DecrementButton = decBtn;

			// Value text
			var valueText = CreateText(stepper.Value.ToString(), 16, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			valueText.transform.SetParent(stepperObj.transform, false);
			var valueLayout = valueText.gameObject.AddComponent<LayoutElement>();
			valueLayout.preferredWidth = 50f;
			valueLayout.minWidth = 40f;
			stepper.ValueText = valueText;

			// Increment button
			S1UnityAction? incHandler = null;
			incHandler = () => onValueChanged(Math.Min(max, stepper.Value + 1));
			var incBtn = CreateButton("+", 18, incHandler);
			incBtn.transform.SetParent(stepperObj.transform, false);
			var incLayout = incBtn.gameObject.AddComponent<LayoutElement>();
			incLayout.preferredWidth = 36f;
			incLayout.minWidth = 36f;
			incLayout.preferredHeight = 36f;
			stepper.IncrementButton = incBtn;

			stepper.Value = initialValue;
			stepper.OnValueChanged = onValueChanged;
			stepper.Min = min;
			stepper.Max = max;

			// Highlight if custom
			if (highlight)
			{
				var img = stepperObj.AddComponent<Image>();
				img.color = new Color(0.3f, 0.5f, 0.3f, 0.3f);
			}

			return stepper;
		}

		/// <summary>
		/// Creates a reset-to-default button.
		/// </summary>
		private Button CreateResetButton(Transform parent, string itemId, bool hasCustom)
		{
			var btnObj = new GameObject("ResetButton");
			btnObj.layer = _parentLayer;
			btnObj.transform.SetParent(parent, false);

			var btn = btnObj.AddComponent<Button>();
			var btnImage = btnObj.AddComponent<Image>();
			btnImage.color = hasCustom ? new Color(0.7f, 0.3f, 0.3f, 0.8f) : new Color(0.3f, 0.3f, 0.3f, 0.5f);
			btnImage.raycastTarget = true;

			var btnLayout = btnObj.AddComponent<LayoutElement>();
			btnLayout.preferredWidth = 70f;
			btnLayout.minWidth = 70f;
			btnLayout.preferredHeight = 36f;

			var btnText = CreateText("Reset", 12, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			btnText.transform.SetParent(btnObj.transform, false);
			var btnTextRect = (RectTransform)btnText.transform;
			btnTextRect.anchorMin = Vector2.zero;
			btnTextRect.anchorMax = Vector2.one;
			btnTextRect.offsetMin = Vector2.zero;
			btnTextRect.offsetMax = Vector2.zero;

			S1UnityAction? resetHandler = null;
			resetHandler = () =>
			{
				if (Config.StorageConfigManager.ResetToDefault(itemId))
				{
					Refresh(); // Will update button color and stepper values
					MelonLogger.Msg($"S1StorageCustomization: Reset '{itemId}' to default.");
				}
			};
			_delegateCache.Add(resetHandler);
			btn.onClick.AddListener(resetHandler);

			// Interactable only if has custom config
			btn.interactable = hasCustom;

			return btn;
		}

		/// <summary>
		/// Creates a standard button with text.
		/// </summary>
		private Button CreateButton(string text, int fontSize, S1UnityAction onClick)
		{
			var btnObj = new GameObject("Button");
			btnObj.layer = _parentLayer;
			var btn = btnObj.AddComponent<Button>();
			var btnImage = btnObj.AddComponent<Image>();
			btnImage.color = new Color(0.2f, 0.2f, 0.25f, 1f);
			btnImage.raycastTarget = true;

			var btnText = CreateText(text, fontSize, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			btnText.transform.SetParent(btnObj.transform, false);
			var btnTextRect = (RectTransform)btnText.transform;
			btnTextRect.anchorMin = Vector2.zero;
			btnTextRect.anchorMax = Vector2.one;
			btnTextRect.offsetMin = Vector2.zero;
			btnTextRect.offsetMax = Vector2.zero;

			_delegateCache.Add(onClick);
			btn.onClick.AddListener(onClick);
			return btn;
		}

		/// <summary>
		/// Creates a text element (legacy Text or TMP TextMeshProUGUI, per the detected label kind).
		/// Returns the common <see cref="Component"/> base: under IL2CPP the generated TMP wrapper
		/// hierarchy does not share UnityEngine.UI.Graphic with the legacy Text type, so Component is
		/// the only base both kinds guarantee. Use <see cref="SetText"/> to update the text later.
		/// </summary>
		/// <param name="text">Initial text.</param>
		/// <param name="fontSize">Font size.</param>
		/// <param name="legacyAlignment">Alignment for legacy Text components.</param>
		/// <param name="tmpAlignment">Alignment for TMP text components.</param>
		/// <returns>The created text component: legacy Text or TMP TextMeshProUGUI, per the detected kind.</returns>
		private Component CreateText(string text, int fontSize, TextAnchor legacyAlignment, S1TmpTextAlignment tmpAlignment)
		{
			var obj = new GameObject("Text");
			obj.layer = _parentLayer;

			// Explicit RectTransform first (the Stack mod pattern): guarantees the rect exists
			// before the text component is added, instead of relying on Unity's auto-add.
			obj.AddComponent<RectTransform>();

			if (_labelKind == PhoneLabelTextKind.Legacy)
			{
				var legacy = obj.AddComponent<Text>();
				legacy.text = text;
				legacy.fontSize = fontSize;
				legacy.alignment = legacyAlignment;
				legacy.color = Color.white;
				if (_legacyFont != null)
					legacy.font = _legacyFont;
				return legacy;
			}
			else
			{
				var tmp = obj.AddComponent<S1TmpTextComponent>();
				tmp.text = text;
				tmp.fontSize = fontSize;
				tmp.alignment = tmpAlignment;
				tmp.color = Color.white;
				if (_tmpFont != null)
					tmp.font = _tmpFont;
				return tmp;
			}
		}

		/// <summary>
		/// Sets the text of a text component created by <see cref="CreateText"/>.
		/// </summary>
		/// <param name="component">The text component (legacy Text or TMP TextMeshProUGUI); null-safe.</param>
		/// <param name="value">The new text.</param>
		private static void SetText(Component? component, string value)
		{
			if (component is Text legacyText)
			{
				legacyText.text = value;
			}
			else if (component is S1TmpTextComponent tmpText)
			{
				tmpText.text = value;
			}
		}

		/// <summary>
		/// Finds the first UISelectable in the hierarchy (for gamepad focus).
		/// </summary>
		private UISelectable? FindFirstSelectable(Transform root)
		{
			if (root == null) return null;
			var selectables = root.GetComponentsInChildren<UISelectable>(true);
			return selectables.Length > 0 ? selectables[0] : null;
		}

		/// <summary>
		/// Called when Total Cells stepper changes. Recomputes CellsPerRow or RowCount to maintain product.
		/// </summary>
		private void OnTotalChanged(string itemId, int newTotal, int currentCellsPerRow, int currentRowCount)
		{
			// Product model: keep CellsPerRow constant, adjust RowCount
			int newRowCount = Math.Max(1, (int)Math.Ceiling((float)newTotal / Math.Max(1, currentCellsPerRow)));
			newRowCount = Math.Min(newRowCount, 5); // Product-model rows limit (1-5); mirrors the Rows stepper
			int adjustedTotal = currentCellsPerRow * newRowCount;

			var config = new Config.StorageConfigEntry(adjustedTotal, currentCellsPerRow, newRowCount);
			if (Config.StorageConfigManager.SetStorageConfig(itemId, config))
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Called when Cells Per Row stepper changes. Recomputes Total or RowCount.
		/// </summary>
		private void OnCellsPerRowChanged(string itemId, int newCellsPerRow, int currentTotal, int currentRowCount)
		{
			// Product model: keep RowCount constant, adjust Total
			int adjustedTotal = newCellsPerRow * currentRowCount;
			adjustedTotal = Math.Min(adjustedTotal, S1StorageEntity.MAX_SLOTS);

			var config = new Config.StorageConfigEntry(adjustedTotal, newCellsPerRow, currentRowCount);
			if (Config.StorageConfigManager.SetStorageConfig(itemId, config))
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Called when Row Count stepper changes. Recomputes Total or CellsPerRow.
		/// </summary>
		private void OnRowCountChanged(string itemId, int newRowCount, int currentTotal, int currentCellsPerRow)
		{
			// Product model: keep CellsPerRow constant, adjust Total
			int adjustedTotal = currentCellsPerRow * newRowCount;
			adjustedTotal = Math.Min(adjustedTotal, S1StorageEntity.MAX_SLOTS);

			var config = new Config.StorageConfigEntry(adjustedTotal, currentCellsPerRow, newRowCount);
			if (Config.StorageConfigManager.SetStorageConfig(itemId, config))
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Refreshes a single item row's UI from the current config.
		/// </summary>
		private void RefreshItemRow(string itemId)
		{
			if (!_itemRows.TryGetValue(itemId, out var rowData)) return;

			var config = Config.StorageConfigManager.GetStorageConfig(itemId,
				Config.StorageConfigManager.TryGetGameDefault(itemId, out var def) ? def : new Config.StorageConfigEntry(5, 5, 1));
			bool hasCustom = Config.StorageConfigManager.CustomStorageConfigs.ContainsKey(itemId);

			rowData.TotalStepper.Value = config.TotalCells;
			SetText(rowData.TotalStepper.ValueText, config.TotalCells.ToString());
			rowData.CellsPerRowStepper.Value = config.CellsPerRow;
			SetText(rowData.CellsPerRowStepper.ValueText, config.CellsPerRow.ToString());
			rowData.RowCountStepper.Value = config.RowCount;
			SetText(rowData.RowCountStepper.ValueText, config.RowCount.ToString());

			// Update reset button state
			rowData.ResetButton.interactable = hasCustom;
			var resetImage = rowData.ResetButton.GetComponent<Image>();
			if (resetImage != null)
				resetImage.color = hasCustom ? new Color(0.7f, 0.3f, 0.3f, 0.8f) : new Color(0.3f, 0.3f, 0.3f, 0.5f);

			// Update stepper highlights
			UpdateStepperHighlight(rowData.TotalStepper, hasCustom);
			UpdateStepperHighlight(rowData.CellsPerRowStepper, hasCustom);
			UpdateStepperHighlight(rowData.RowCountStepper, hasCustom);
		}

		private void UpdateStepperHighlight(Stepper stepper, bool highlight)
		{
			var img = stepper.DecrementButton?.transform.parent?.GetComponent<Image>();
			if (img != null)
				img.color = highlight ? new Color(0.3f, 0.5f, 0.3f, 0.3f) : new Color(0f, 0f, 0f, 0f);
		}

		/// <summary>
		/// Refreshes the entire UI from the current config.
		/// </summary>
		public void Refresh()
		{
			foreach (var itemId in _itemRows.Keys.ToList())
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Destroys the UI and cleans up.
		/// </summary>
		public void Destroy()
		{
			if (_root != null)
			{
				for (int i = _root.childCount - 1; i >= 0; i--)
					Object.Destroy(_root.GetChild(i).gameObject);
			}

			_categorySections.Clear();
			_itemRows.Clear();
			_delegateCache.Clear();
			_root = null;
			_scrollContent = null;
			FirstSelectable = null;
			_attachedPanel = null;
		}

		/// <summary>
		/// Internal stepper state.
		/// </summary>
		private class Stepper
		{
			public int Value { get; set; }
			public int Min { get; set; }
			public int Max { get; set; }
			public Action<int>? OnValueChanged { get; set; }
			public Button? DecrementButton { get; set; }
			public Button? IncrementButton { get; set; }
			public Component? ValueText { get; set; }
		}
	}
}