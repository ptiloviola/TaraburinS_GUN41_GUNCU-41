using System.IO;
using Installers;
using Presenters.Menu;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Views;

namespace Editor
{
    public static class BonusSetupMenu
    {
        private const string BonusPrefabPath = "Assets/Resources/Bonus.prefab";
        private const string GameScenePath = "Assets/Scenes/Game.unity";
        private const string MainScenePath = "Assets/Scenes/Main.unity";

        [MenuItem("Tools/Setup Bonus Prefab & UI")]
        public static void SetupAll()
        {
            var bonusPrefab = CreateOrUpdateBonusPrefab();
            SetupGameScene(bonusPrefab);
            SetupMainScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[BonusSetupMenu] Bonus prefab (Star/Hearth primitives) and UI in Game & Main scenes configured successfully!");
        }

        private static GameObject CreateOrUpdateBonusPrefab()
        {
            var go = new GameObject("Bonus");
            var collider = go.AddComponent<CircleCollider2D>();
            collider.isTrigger = true;
            collider.radius = 0.4f;

            var squareSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            var circleSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

            var starVisual = CreateStarVisual(go.transform, squareSprite);
            var hearthVisual = CreateHearthVisual(go.transform, squareSprite, circleSprite);

            var view = go.AddComponent<BonusView>();
            var so = new SerializedObject(view);
            so.FindProperty("_starVisual").objectReferenceValue = starVisual;
            so.FindProperty("_hearthVisual").objectReferenceValue = hearthVisual;
            so.ApplyModifiedPropertiesWithoutUndo();

            var directory = Path.GetDirectoryName(BonusPrefabPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, BonusPrefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        private static GameObject CreateStarVisual(Transform parent, Sprite squareSprite)
        {
            var starRoot = new GameObject("StarVisual");
            starRoot.transform.SetParent(parent, false);
            var starColor = new Color(1f, 0.84f, 0f, 1f);

            CreateSpritePart("SquareA", starRoot.transform, squareSprite, starColor, Vector3.zero, new Vector3(1.5f, 1.5f, 1f), 0f);
            CreateSpritePart("SquareB", starRoot.transform, squareSprite, starColor, Vector3.zero, new Vector3(1.5f, 1.5f, 1f), 45f);
            return starRoot;
        }

        private static GameObject CreateHearthVisual(Transform parent, Sprite squareSprite, Sprite circleSprite)
        {
            var hearthRoot = new GameObject("HearthVisual");
            hearthRoot.transform.SetParent(parent, false);
            var hearthColor = new Color(0.95f, 0.2f, 0.3f, 1f);

            CreateSpritePart("LeftLobe", hearthRoot.transform, circleSprite, hearthColor, new Vector3(-0.12f, 0.1f, 0f), new Vector3(2.0f, 2.0f, 1f), 0f);
            CreateSpritePart("RightLobe", hearthRoot.transform, circleSprite, hearthColor, new Vector3(0.12f, 0.1f, 0f), new Vector3(2.0f, 2.0f, 1f), 0f);
            CreateSpritePart("BottomDiamond", hearthRoot.transform, squareSprite, hearthColor, new Vector3(0f, -0.05f, 0f), new Vector3(1.1f, 1.1f, 1f), 45f);
            return hearthRoot;
        }

        private static void CreateSpritePart(
            string name,
            Transform parent,
            Sprite sprite,
            Color color,
            Vector3 localPosition,
            Vector3 localScale,
            float zRotation)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = localScale;
            part.transform.localRotation = Quaternion.Euler(0f, 0f, zRotation);

            var sr = part.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            sr.sortingOrder = 5;
        }

        private static void SetupGameScene(GameObject bonusPrefab)
        {
            var scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Single);

            var installer = Object.FindObjectOfType<GameInstaller>();
            if (installer != null)
            {
                var installerSo = new SerializedObject(installer);
                installerSo.FindProperty("_bonus").objectReferenceValue = bonusPrefab;
                installerSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(installer);
            }

            var existingPresenter = Object.FindObjectOfType<BonusUIPresenter>();
            if (existingPresenter != null)
            {
                Object.DestroyImmediate(existingPresenter.gameObject);
            }

            var uiObject = GameObject.Find("UI");
            if (uiObject != null)
            {
                var panel = CreateUIPanel("BonusPanel", uiObject.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -20f), new Vector2(280f, 90f));
                var presenter = panel.AddComponent<BonusUIPresenter>();

                var starText = CreateTMPText("StarsText", panel.transform, "Stars: 0", new Vector2(0f, 22f), Color.white, TextAlignmentOptions.Right, 34f);
                var hearthText = CreateTMPText("HearthsText", panel.transform, "Hearths: 0", new Vector2(0f, -22f), Color.white, TextAlignmentOptions.Right, 34f);

                var so = new SerializedObject(presenter);
                so.FindProperty("_starCountText").objectReferenceValue = starText;
                so.FindProperty("_hearthCountText").objectReferenceValue = hearthText;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(presenter);
            }

            EditorSceneManager.SaveScene(scene);
        }

        private static void SetupMainScene()
        {
            var scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);

            var startButton = GameObject.Find("StartButton");
            if (startButton != null)
            {
                var rect = startButton.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(0f, -130f);
                EditorUtility.SetDirty(rect);
            }

            var bestLabel = GameObject.Find("BestScoreLabel");
            if (bestLabel != null)
            {
                var rect = bestLabel.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(0f, -140f);
                EditorUtility.SetDirty(rect);
            }

            var bestValue = GameObject.Find("BestScoreValue");
            if (bestValue != null)
            {
                var rect = bestValue.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(0f, -200f);
                EditorUtility.SetDirty(rect);
            }

            var existingPresenter = Object.FindObjectOfType<MainMenuBonusPresenter>();
            if (existingPresenter != null)
            {
                Object.DestroyImmediate(existingPresenter.gameObject);
            }

            var menuObject = GameObject.Find("Menu");
            if (menuObject != null)
            {
                var panel = CreateUIPanel("LastSessionBonuses", menuObject.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -260f), new Vector2(360f, 90f));
                var presenter = panel.AddComponent<MainMenuBonusPresenter>();

                var starText = CreateTMPText("LastStarsText", panel.transform, "Stars: 0", new Vector2(0f, 22f), Color.white, TextAlignmentOptions.Center, 34f);
                var hearthText = CreateTMPText("LastHearthsText", panel.transform, "Hearths: 0", new Vector2(0f, -22f), Color.white, TextAlignmentOptions.Center, 34f);

                var so = new SerializedObject(presenter);
                so.FindProperty("_starCountText").objectReferenceValue = starText;
                so.FindProperty("_hearthCountText").objectReferenceValue = hearthText;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(presenter);
            }

            EditorSceneManager.SaveScene(scene);
        }

        private static GameObject CreateUIPanel(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPosition, Vector2 sizeDelta)
        {
            var panel = new GameObject(name, typeof(RectTransform));
            panel.transform.SetParent(parent, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = anchorMin;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = sizeDelta;
            return panel;
        }

        private static TextMeshProUGUI CreateTMPText(
            string name,
            Transform parent,
            string defaultText,
            Vector2 anchoredPosition,
            Color color,
            TextAlignmentOptions alignment,
            float fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(280f, 44f);
            rect.anchoredPosition = anchoredPosition;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = defaultText;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = alignment;
            return tmp;
        }
    }
}
