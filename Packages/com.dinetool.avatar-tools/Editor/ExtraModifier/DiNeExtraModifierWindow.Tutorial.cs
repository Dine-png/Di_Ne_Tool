using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DiNeTool.ExtraModifier.Editor
{
    internal sealed partial class DiNeExtraModifierWindow
    {
        private DiNeGuidedTutorial guidedTutorial;
        private GameObject tutorialAnalyzedSource, tutorialAnalyzedTarget;

        private void OnGUI()
        {
            ConfigureTutorial();
            guidedTutorial.BeginFrame();
            try { DrawToolGUI(); guidedTutorial.Validate(); }
            catch (ExitGUIException) { guidedTutorial.AbortFrame(); throw; }
            finally { guidedTutorial.EndFrame(); }
        }

        private void ConfigureTutorial()
        {
            if (guidedTutorial == null) guidedTutorial = new DiNeGuidedTutorial(this, "ExtraModifier");
            guidedTutorial.Configure("Transplant", "Prefab functionality", "프리팹 기능 이식", "プレハブ機能の移植", new[]
            {
                DiNeTutorialStep.Required("Source", "The source contains settings to recover after editing a model, such as Modular Avatar, PhysBones, colliders and constraints. Assign the original object to copy functionality from.", "원본에는 모델 수정 후 다시 붙일 Modular Avatar·PhysBone·콜라이더·Constraint 등의 설정이 들어 있습니다. 기능을 가져올 원본 오브젝트를 넣으세요.", "元データにはモデル編集後に引き継ぐModular Avatar・PhysBone・コライダー・Constraintなどの設定が入っています。 機能をコピーする元のオブジェクトを指定してください。", () => transplantSource != null && PrefabStageUtility.GetPrefabStage(transplantSource) == null && (EditorUtility.IsPersistent(transplantSource) || TutorialSceneObject(transplantSource))),
                DiNeTutorialStep.Required("Target", "The target receives those settings while retaining its edited meshes and existing object placement. Assign the revised model from a separate hierarchy.", "대상은 수정한 메쉬와 기존 오브젝트 배치를 유지하면서 원본의 설정을 받습니다. 원본과 다른 계층의 수정 모델을 넣으세요.", "対象は編集したメッシュと既存オブジェクトの配置を保持し、元データの設定を受け取ります。 元と別の階層にある修正済みモデルを指定してください。", TutorialTransplantInputs),
                DiNeTutorialStep.Optional("Rules", "Transferred components and added non-mesh objects are remapped to the target; animation paths may need manual repair after mesh renaming or merging. Read which data will be transplanted.", "컴포넌트·추가 비메쉬 오브젝트를 대상에 맞춰 옮기며 메쉬 이름 변경·병합 뒤 애니메이션 경로는 직접 수정해야 할 수 있습니다. 이식할 데이터의 범위를 확인하세요.", "コンポーネントと追加の非メッシュオブジェクトを対象へ対応させて移し、メッシュ名変更・統合後のアニメーションパスは手動修正が必要な場合があります。 移植するデータの範囲を確認してください。"),
                DiNeTutorialStep.Required("Analyze", "Analysis compares source and target hierarchies and previews which components can transfer without changing the target. Press Analyze to inspect matching objects.", "분석은 원본·대상 계층을 비교해 대상을 변경하지 않고 옮길 수 있는 컴포넌트를 미리 확인합니다. 분석을 눌러 오브젝트 대응 상태를 확인하세요.", "分析は元データと対象の階層を比較し、対象を変更せずに移植可能なコンポーネントを事前確認します。 分析を押してオブジェクトの対応を確認してください。", () => TutorialTransplantInputs() && transplantReport != null && transplantReport.Succeeded && tutorialAnalyzedSource == transplantSource && tutorialAnalyzedTarget == transplantTarget),
                DiNeTutorialStep.Optional("Report", "Counts show matched and added objects, copied components and skipped data so you can judge the planned transfer. Read the analysis counts and warnings.", "대응·추가 오브젝트와 복사할 컴포넌트·제외 데이터를 보여줘 예정된 이식을 판단할 수 있습니다. 분석 개수와 경고를 확인하세요.", "対応・追加するオブジェクト、コピーするコンポーネント、除外データの件数から移植内容を判断できます。 分析の件数と警告を確認してください。"),
                DiNeTutorialStep.Optional("Details", "Detailed warnings identify ambiguous names and missing target references that could leave a transferred feature incomplete. Expand details to inspect skipped items and references.", "상세 경고는 이름 중복이나 대응 참조 누락처럼 이식된 기능이 불완전해질 수 있는 부분을 짚어줍니다. 상세를 펼쳐 건너뛴 항목과 참조를 확인하세요.", "詳細警告は名前の重複や対応先の参照不足など、移植した機能が不完全になる可能性のある箇所を示します。 詳細を開いてスキップした項目と参照を確認してください。"),
                DiNeTutorialStep.Optional("Execute", "Execute edits the assigned target directly and keeps the source; Undo can restore the target's previous state. Press Execute to transplant functionality.", "실행은 지정한 대상을 직접 수정하며 원본은 보존하고 Undo로 대상의 이전 상태를 되돌릴 수 있습니다. 기능을 이식하려면 실행을 누르세요.", "実行は指定した対象を直接変更し、元データは保持します。Undoで対象を以前の状態へ戻せます。 機能を移植するには、実行を押してください。"),
                DiNeTutorialStep.Optional("SelectResult", "The result is the same target object with transferred settings, ready for checking the components and references. Press Select Target to reveal the result.", "결과는 설정이 이식된 같은 대상 오브젝트이며 컴포넌트·참조를 확인할 수 있습니다. 대상 선택을 눌러 결과 오브젝트를 확인하세요.", "結果は設定を移植した同じ対象オブジェクトで、コンポーネントや参照を確認できます。 対象を選択して結果のオブジェクトを確認してください。")
            },
                overviewEn: "Restore an outfit or avatar's prefab functionality after editing its model, such as an FBX revised in a modeling app. Transfer Modular Avatar settings, PhysBones, colliders, constraints and added non-mesh objects onto the assigned revised scene object while retaining its edited meshes and existing placement. Analyze matches and unresolved references first, then execute; the source is preserved and Undo can restore the target.",
                overviewKo: "모델링 앱에서 FBX를 수정한 뒤 의상·아바타 프리팹의 기능을 다시 붙일 때 사용합니다. Modular Avatar 설정·PhysBone·콜라이더·Constraint·추가 비메쉬 오브젝트를 수정한 씬 오브젝트에 이식하며 수정 메쉬와 기존 배치를 유지합니다. 먼저 대응 관계와 해결되지 않은 참조를 분석한 뒤 실행하며, 원본은 보존하고 Undo로 대상의 이전 상태를 복원할 수 있습니다.",
                overviewJa: "モデリングアプリでFBXを編集した後などに、衣装・アバターのPrefab機能を付け直すために使います。Modular Avatar設定・PhysBone・コライダー・Constraint・追加の非メッシュオブジェクトを、編集したメッシュと既存の配置を保持したまま指定したシーンオブジェクトへ移植します。先に対応関係と未解決の参照を分析してから実行します。元データは保持され、Undoで対象を以前の状態へ戻せます。");
        }

        private static bool TutorialSceneObject(GameObject value)
        {
            return value != null && !EditorUtility.IsPersistent(value) && value.scene.IsValid() && value.scene.isLoaded &&
                !EditorSceneManager.IsPreviewScene(value.scene) && PrefabStageUtility.GetPrefabStage(value) == null;
        }

        private bool TutorialTransplantInputs()
        {
            return transplantSource != null && TutorialSceneObject(transplantTarget) && !EditorApplication.isPlayingOrWillChangePlaymode &&
                transplantSource != transplantTarget && !transplantSource.transform.IsChildOf(transplantTarget.transform) &&
                !transplantTarget.transform.IsChildOf(transplantSource.transform);
        }
    }

    internal sealed partial class DiNeFocusEditor
    {
        private DiNeGuidedTutorial guidedTutorial;
        private void ConfigureTutorial()
        {
            if (guidedTutorial == null) guidedTutorial = new DiNeGuidedTutorial(this, "LegacyFocus");
            guidedTutorial.Configure("Focus", "Legacy Focus", "기존 Focus", "従来のFocus", new[]
            {
                DiNeTutorialStep.Optional("Info", "Focus was designed to correct focus blur from high material render queues, but the feature is currently sealed. Read the current Focus component status.", "Focus는 머티리얼의 높은 렌더 큐로 생기는 포커스 블러를 보정하는 기능이지만 현재는 봉인되어 있습니다. 현재 Focus 컴포넌트의 상태를 확인하세요.", "Focusはマテリアルの高いレンダーキューによるフォーカスブラーを補正する機能ですが、現在は封印されています。 現在のFocusコンポーネントの状態を確認してください。"),
                DiNeTutorialStep.Optional("Build", "The current sealed component performs no correction in Play Mode or avatar builds. Read the build-processing notice.", "현재 봉인된 컴포넌트는 플레이 모드·아바타 빌드에서 보정을 실행하지 않습니다. 빌드 적용 안내를 확인하세요.", "現在の封印されたコンポーネントは、プレイモードやアバタービルドで補正処理を行いません。 ビルド処理の案内を確認してください。"),
                DiNeTutorialStep.Optional("Removal", "Removing this legacy component cleans up the unused Focus setup on the avatar. Use Remove Component in the component menu to remove Focus.", "이 기존 컴포넌트를 제거하면 아바타에서 사용하지 않는 Focus 설정을 정리할 수 있습니다. 제거하려면 컴포넌트 메뉴의 Remove Component를 선택하세요.", "この従来のコンポーネントを削除すると、アバター上の使用していないFocus設定を整理できます。 削除するには、コンポーネントメニューのRemove Componentを選んでください。")
            },
                overviewEn: "This is the legacy Focus component for correcting focus blur associated with excessive outfit material render queues. The feature is currently sealed and performs no correction in Play Mode or avatar builds. This inspector explains that status and how to remove the unused component.",
                overviewKo: "의상 머티리얼의 과도한 렌더 큐로 생기는 포커스 블러를 보정하던 기존 Focus 컴포넌트입니다. 현재는 기능이 봉인되어 플레이 모드·아바타 빌드에서 보정을 실행하지 않습니다. 이 인스펙터에서 상태와 사용하지 않는 컴포넌트를 제거하는 방법을 안내합니다.",
                overviewJa: "衣装マテリアルの高すぎるレンダーキューによるフォーカスブラーを補正する従来のFocusコンポーネントです。現在は機能が封印され、プレイモードやアバタービルドで補正処理を行いません。このInspectorでは状態と使用していないコンポーネントの削除方法を案内します。");
        }
        private void OnDisable() => guidedTutorial?.Suspend();
    }
}
