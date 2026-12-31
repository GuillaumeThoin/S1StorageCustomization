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
	/// Mirrors StackEditorUi but with two independent values per item (total cells and cells per row);
	/// the visible row count is derived by the game and is not edited here.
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
		/// Row layout metrics for the manual-anchor geometry (the Stack mod pattern): every row
		/// child is positioned by explicit anchors/offsets instead of nested HorizontalLayoutGroups.
		/// </summary>
		private const float NameLeftInset = 8f;
		private const float EdgeGap = 8f;
		private const float GroupGap = 8f;
		private const float StepperLabelWidth = 40f;
		private const float StepperButtonWidth = 36f;
		private const float StepperValueWidth = 50f;
		private const float StepperInnerGap = 4f;
		private const float ResetButtonWidth = 70f;

		/// <summary>
		/// Width of one stepper cluster: label + decrement button + value + increment button + gaps.
		/// </summary>
		private const float StepperClusterWidth =
			StepperLabelWidth + StepperButtonWidth + StepperValueWidth + StepperButtonWidth + 3f * StepperInnerGap;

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
		/// Cached item rows: itemId -> (row GameObject, total stepper, cellsPerRow stepper, reset button).
		/// </summary>
		private readonly Dictionary<string, (GameObject Row, Stepper TotalStepper, Stepper CellsPerRowStepper, Button ResetButton)> _itemRows
			= new Dictionary<string, (GameObject, Stepper, Stepper, Button)>();

		/// <summary>
		/// One-shot guard for the invisible-name diagnostic (see <see cref="CreateItemRow"/>).
		/// </summary>
		private bool _diagnosticLogged;

		/// <summary>
		/// One-shot guard for the row geometry diagnostic (see <see cref="Build"/>).
		/// </summary>
		private bool _geometryLogged;

		/// <summary>
		/// One-shot guard for the reset-button stage checkpoints (see <see cref="CreateResetButton"/>);
		/// temporary scaffolding while the Mono NullReferenceException there is being pinned down.
		/// </summary>
		private bool _resetStagesLogged;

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

			// One-shot geometry diagnostic: dump the first row's child rects so the log shows
			// where every element actually ended up after the layout pass.
			if (!_geometryLogged && _itemRows.Count > 0)
			{
				_geometryLogged = true;
				foreach (var kvp in _itemRows)
				{
					Transform rowTransform = kvp.Value.Row.transform;
					RectTransform rowRect = (RectTransform)rowTransform;
					MelonLogger.Msg($"S1StorageCustomization: geometry diagnostic for '{kvp.Key}': row size={rowRect.sizeDelta} pos={rowRect.anchoredPosition}; children:");
					for (int i = 0; i < rowTransform.childCount; i++)
					{
						Transform child = rowTransform.GetChild(i);
						RectTransform childRect = (RectTransform)child;
						MelonLogger.Msg($"  - {child.name}: size={childRect.sizeDelta} pos={childRect.anchoredPosition} anchors=({childRect.anchorMin},{childRect.anchorMax}) active={child.gameObject.activeSelf}");
					}

					break;
				}
			}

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
			rowRect.anchorMin = new Vector2(0f, 1f);
			rowRect.anchorMax = new Vector2(1f, 1f);
			rowRect.pivot = new Vector2(0.5f, 1f);
			rowRect.sizeDelta = new Vector2(0f, ItemRowHeight);
			rowRect.localRotation = Quaternion.identity;
			rowRect.localScale = Vector3.one;

			// The content's VerticalLayoutGroup controls the row rect; the LayoutElement states the
			// row's own height request.
			var rowHeight = row.AddComponent<LayoutElement>();
			rowHeight.preferredHeight = ItemRowHeight;
			rowHeight.flexibleHeight = 0f;

			var rowImage = row.AddComponent<Image>();
			rowImage.color = new Color(0.1f, 0.1f, 0.15f, 0.8f);
			rowImage.raycastTarget = false;

			// Manual-anchor geometry (the Stack mod pattern), right to left: Reset button, Cols
			// cluster, Cells cluster; the item name stretches across the remaining left space.
			// Explicit offsets keep glyph visibility independent of layout-group child sizing.
			float resetRight = -EdgeGap;
			float colsRight = -(EdgeGap + ResetButtonWidth + GroupGap);
			float cellsRight = colsRight - GroupGap - StepperClusterWidth;
			float nameRight = cellsRight - StepperClusterWidth;

			// Item name label: stretched from the left inset to the first control cluster.
			var nameLabel = CreateText(entry.ItemName, 14, TextAnchor.MiddleLeft, S1TmpTextAlignment.Left);
			nameLabel.transform.SetParent(row.transform, false);
			var nameRect = (RectTransform)nameLabel.transform;
			nameRect.anchorMin = new Vector2(0f, 0f);
			nameRect.anchorMax = new Vector2(1f, 1f);
			nameRect.pivot = new Vector2(0.5f, 0.5f);
			nameRect.offsetMin = new Vector2(NameLeftInset, 0f);
			nameRect.offsetMax = new Vector2(nameRight, 0f);
			nameRect.localRotation = Quaternion.identity;
			nameRect.localScale = Vector3.one;

			// Get current config (custom or default)
			var config = Config.StorageConfigManager.GetStorageConfig(entry.ItemId, 
				Config.StorageConfigManager.TryGetGameDefault(entry.ItemId, out var def) ? def : new Config.StorageConfigEntry(5, 5));
			bool hasCustom = Config.StorageConfigManager.CustomStorageConfigs.ContainsKey(entry.ItemId);

			// One-shot diagnostic for the invisible-name investigation: record the resolved text
			// kind and font state plus the first row's name string, so the MelonLoader log shows
			// whether the label data reaches the UI at all.
			if (!_diagnosticLogged)
			{
				_diagnosticLogged = true;
				MelonLogger.Msg($"S1StorageCustomization: editor diagnostic - labelKind={_labelKind}, legacyFont={(_legacyFont != null ? "set" : "null")}, tmpFont={(_tmpFont != null ? "set" : "null")}, firstItem='{entry.ItemId}' name='{entry.ItemName}' (len={entry.ItemName?.Length ?? 0}), parentLayer={_parentLayer}.");
			}

			// Stepper: total cells (game: StorageEntity.SlotCount)
			var totalStepper = CreateStepper(row.transform, "Cells", config.TotalCells, 1, S1StorageEntity.MAX_SLOTS,
				(v) => OnTotalChanged(entry.ItemId, v), hasCustom, cellsRight);

			// Stepper: cells per row (game: StorageEntity.DisplayRowCount = grid columns; game range 1-5)
			var cellsPerRowStepper = CreateStepper(row.transform, "Cols", config.CellsPerRow, 1, Config.StorageConfigManager.MaxCellsPerRow,
				(v) => OnCellsPerRowChanged(entry.ItemId, v), hasCustom, colsRight);

			// Reset button
			var resetButton = CreateResetButton(row.transform, entry.ItemId, hasCustom, resetRight);

			// Cache for refresh
			_itemRows[entry.ItemId] = (row, totalStepper, cellsPerRowStepper, resetButton);

			// Set first selectable if not set
			if (FirstSelectable == null)
				FirstSelectable = totalStepper.DecrementButton?.GetComponent<UISelectable>() ?? totalStepper.IncrementButton?.GetComponent<UISelectable>();
		}

		/// <summary>
		/// Creates a stepper control (label + decrement button + value text + increment button)
		/// with manual-anchor geometry: the cluster is pinned by its right edge and its children
		/// are placed at fixed offsets inside it, so nothing depends on layout-group child sizing.
		/// </summary>
		/// <param name="parent">The row transform the cluster is parented to.</param>
		/// <param name="label">The cluster's caption ("Cells" / "Cols").</param>
		/// <param name="initialValue">Initial stepper value.</param>
		/// <param name="min">Minimum value.</param>
		/// <param name="max">Maximum value.</param>
		/// <param name="onValueChanged">Raised when the value changes.</param>
		/// <param name="highlight">True when the item has a custom config (green tint).</param>
		/// <param name="rightEdge">Anchored position X of the cluster's right edge, relative to the row's right edge.</param>
		/// <returns>The stepper context.</returns>
		private Stepper CreateStepper(Transform parent, string label, int initialValue, int min, int max, Action<int> onValueChanged, bool highlight, float rightEdge)
		{
			var stepperObj = new GameObject($"Stepper_{label}");
			stepperObj.layer = _parentLayer;
			stepperObj.transform.SetParent(parent, false);

			var clusterRect = stepperObj.AddComponent<RectTransform>();
			clusterRect.anchorMin = new Vector2(1f, 0.5f);
			clusterRect.anchorMax = new Vector2(1f, 0.5f);
			clusterRect.pivot = new Vector2(1f, 0.5f);
			clusterRect.anchoredPosition = new Vector2(rightEdge, 0f);
			clusterRect.sizeDelta = new Vector2(StepperClusterWidth, ItemRowHeight);
			clusterRect.localRotation = Quaternion.identity;
			clusterRect.localScale = Vector3.one;

			var stepper = new Stepper();

			// Label: left end of the cluster, full row height, centered text.
			var labelText = CreateText(label, 12, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			labelText.transform.SetParent(stepperObj.transform, false);
			PlaceRect(labelText, 0f, StepperLabelWidth, ItemRowHeight);

			// Decrement button
			S1UnityAction? decHandler = null;
			decHandler = () => onValueChanged(Math.Max(min, stepper.Value - 1));
			var decBtn = CreateButton("-", 18, decHandler);
			decBtn.transform.SetParent(stepperObj.transform, false);
			PlaceRect(decBtn, StepperLabelWidth + StepperInnerGap, StepperButtonWidth, StepperButtonWidth);
			stepper.DecrementButton = decBtn;

			// Value text
			var valueText = CreateText(stepper.Value.ToString(), 16, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			valueText.transform.SetParent(stepperObj.transform, false);
			PlaceRect(valueText, StepperLabelWidth + StepperButtonWidth + 2f * StepperInnerGap, StepperValueWidth, ItemRowHeight);
			stepper.ValueText = valueText;

			// Increment button
			S1UnityAction? incHandler = null;
			incHandler = () => onValueChanged(Math.Min(max, stepper.Value + 1));
			var incBtn = CreateButton("+", 18, incHandler);
			incBtn.transform.SetParent(stepperObj.transform, false);
			PlaceRect(incBtn, StepperLabelWidth + StepperButtonWidth + StepperValueWidth + 3f * StepperInnerGap, StepperButtonWidth, StepperButtonWidth);
			stepper.IncrementButton = incBtn;

			stepper.Value = initialValue;
			// The value text was created while the value was still 0; seed it with the
			// initial value so rows show their real config on first open (RefreshItemRow
			// keeps it in sync afterwards).
			SetText(stepper.ValueText, initialValue.ToString());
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
		/// Positions a UI child at a fixed left offset inside a manually anchored cluster:
		/// vertically stretched for text, vertically centered for buttons (caller-chosen height).
		/// </summary>
		/// <param name="component">The child component whose transform is positioned.</param>
		/// <param name="left">Left offset in Unity units from the cluster's left edge.</param>
		/// <param name="width">Child width.</param>
		/// <param name="height">Child height.</param>
		private static void PlaceRect(Component component, float left, float width, float height)
		{
			RectTransform rect = (RectTransform)component.transform;
			rect.anchorMin = new Vector2(0f, 0.5f);
			rect.anchorMax = new Vector2(0f, 0.5f);
			rect.pivot = new Vector2(0f, 0.5f);
			rect.anchoredPosition = new Vector2(left, 0f);
			rect.sizeDelta = new Vector2(width, height);
			rect.localRotation = Quaternion.identity;
			rect.localScale = Vector3.one;
		}

		/// <summary>
		/// Creates a reset-to-default button with manual-anchor geometry.
		/// </summary>
		/// <param name="parent">The row transform the button is parented to.</param>
		/// <param name="itemId">The item whose config the button resets.</param>
		/// <param name="hasCustom">True when the item has a custom config (red tint, interactable).</param>
		/// <param name="rightEdge">Anchored position X of the button's right edge, relative to the row's right edge.</param>
		/// <returns>The reset button.</returns>
		private Button CreateResetButton(Transform parent, string itemId, bool hasCustom, float rightEdge)
		{
			bool stage = !_resetStagesLogged;
			var btnObj = new GameObject("ResetButton");
			btnObj.layer = _parentLayer;
			btnObj.transform.SetParent(parent, false);

			var btn = btnObj.AddComponent<Button>();
			var btnImage = btnObj.AddComponent<Image>();
			if (stage)
			{
				MelonLogger.Msg("S1StorageCustomization: reset stages: 1 components created.");
			}

			btnImage.color = hasCustom ? new Color(0.7f, 0.3f, 0.3f, 0.8f) : new Color(0.3f, 0.3f, 0.3f, 0.5f);
			btnImage.raycastTarget = true;

			// The GameObject always owns a RectTransform by default; take it via cast instead of
			// AddComponent, whose Mono return value proved unreliable here (NullReferenceException).
			var btnRect = (RectTransform)btnObj.transform;
			if (stage)
			{
				MelonLogger.Msg("S1StorageCustomization: reset stages: 2 rect created.");
			}

			btnRect.anchorMin = new Vector2(1f, 0.5f);
			btnRect.anchorMax = new Vector2(1f, 0.5f);
			btnRect.pivot = new Vector2(1f, 0.5f);
			btnRect.anchoredPosition = new Vector2(rightEdge, 0f);
			btnRect.sizeDelta = new Vector2(ResetButtonWidth, StepperButtonWidth);
			btnRect.localRotation = Quaternion.identity;
			btnRect.localScale = Vector3.one;
			if (stage)
			{
				MelonLogger.Msg("S1StorageCustomization: reset stages: 2b rect configured.");
			}

			var btnText = CreateText("Reset", 12, TextAnchor.MiddleCenter, S1TmpTextAlignment.Center);
			if (stage)
			{
				MelonLogger.Msg("S1StorageCustomization: reset stages: 3 text created.");
			}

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
			if (stage)
			{
				MelonLogger.Msg("S1StorageCustomization: reset stages: 4 onClick wired.");
			}

			// Interactable only if has custom config
			btn.interactable = hasCustom;
			if (stage)
			{
				_resetStagesLogged = true;
				MelonLogger.Msg("S1StorageCustomization: reset stages: 5 interactable ok; CreateResetButton complete.");
			}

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
		/// Called when Total Cells stepper changes. The sibling value is read live from the
		/// config layer, never from a build-time snapshot (a snapshot would write the
		/// stale field back on every press).
		/// </summary>
		private void OnTotalChanged(string itemId, int newTotal)
		{
			var current = CurrentConfig(itemId);
			var config = new Config.StorageConfigEntry(newTotal, current.CellsPerRow);
			if (Config.StorageConfigManager.SetStorageConfig(itemId, config))
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Called when Cells Per Row stepper changes. The sibling value is read live from the
		/// config layer, never from a build-time snapshot (a snapshot would write the
		/// stale field back on every press).
		/// </summary>
		private void OnCellsPerRowChanged(string itemId, int newCellsPerRow)
		{
			var current = CurrentConfig(itemId);
			var config = new Config.StorageConfigEntry(current.TotalCells, newCellsPerRow);
			if (Config.StorageConfigManager.SetStorageConfig(itemId, config))
			{
				RefreshItemRow(itemId);
			}
		}

		/// <summary>
		/// Current effective config for an item (custom if set, else the game default),
		/// read live from the config layer at call time.
		/// </summary>
		/// <param name="itemId">The item ID to look up.</param>
		/// <returns>The current storage config entry.</returns>
		private static Config.StorageConfigEntry CurrentConfig(string itemId)
		{
			return Config.StorageConfigManager.GetStorageConfig(itemId,
				Config.StorageConfigManager.TryGetGameDefault(itemId, out var def) ? def : new Config.StorageConfigEntry(5, 5));
		}

		/// <summary>
		/// Refreshes a single item row's UI from the current config.
		/// </summary>
		private void RefreshItemRow(string itemId)
		{
			if (!_itemRows.TryGetValue(itemId, out var rowData)) return;

			var config = Config.StorageConfigManager.GetStorageConfig(itemId,
				Config.StorageConfigManager.TryGetGameDefault(itemId, out var def) ? def : new Config.StorageConfigEntry(5, 5));
			bool hasCustom = Config.StorageConfigManager.CustomStorageConfigs.ContainsKey(itemId);

			rowData.TotalStepper.Value = config.TotalCells;
			SetText(rowData.TotalStepper.ValueText, config.TotalCells.ToString());
			rowData.CellsPerRowStepper.Value = config.CellsPerRow;
			SetText(rowData.CellsPerRowStepper.ValueText, config.CellsPerRow.ToString());

			// Update reset button state
			rowData.ResetButton.interactable = hasCustom;
			var resetImage = rowData.ResetButton.GetComponent<Image>();
			if (resetImage != null)
				resetImage.color = hasCustom ? new Color(0.7f, 0.3f, 0.3f, 0.8f) : new Color(0.3f, 0.3f, 0.3f, 0.5f);

			// Update stepper highlights
			UpdateStepperHighlight(rowData.TotalStepper, hasCustom);
			UpdateStepperHighlight(rowData.CellsPerRowStepper, hasCustom);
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