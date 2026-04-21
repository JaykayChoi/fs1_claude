import math, os, uuid
import numpy as np
from PIL import Image

src_dir = 'C:/work/fs1_claude/reference/260421/deco/nami_deco3'
dst_dir = 'C:/work/fs1_claude/FS1/Assets/Resources/Art/Facility'

# (src_stem, deco_name, cols, rows, frame_count)
CONFIGS = [
    ('Facility_Eco_IceFishing',          'IceFishing',          2, 2, 3),
    ('Facility_Eco_NeolttwigiSheep',     'NeolttwigiSheep',     2, 1, 2),
    ('Facility_Eco_NewYearBalloon',      'NewYearBalloon',      3, 2, 6),
    ('Facility_Eco_RiceCakeSoupIronPot', 'RiceCakeSoupIronPot', 2, 2, 4),
    ('Facility_Eco_ShieldKite',          'ShieldKite',          3, 2, 6),
]


def make_sprite_entry(name, x, y, w, h, sheet_h, sprite_id, internal_id):
    # Unity rect y uses bottom-left origin
    unity_y = sheet_h - y - h
    return '\n'.join([
        f"  - rect:",
        f"      serializedVersion: 2",
        f"      x: {x}",
        f"      y: {unity_y}",
        f"      width: {w}",
        f"      height: {h}",
        f"    alignment: 7",
        f"    pivot: {{x: 0.5, y: 0}}",
        f"    border: {{x: 0, y: 0, z: 0, w: 0}}",
        f"    outline: []",
        f"    physicsShape: []",
        f"    tessellationDetail: -1",
        f"    name: {name}",
        f"    spriteID: {sprite_id}",
        f"    internalID: {internal_id}",
        f"    vertices: []",
        f"    indices: ",
        f"    edges: []",
        f"    weights: []",
    ])


def make_meta_multiple(texture_guid, sprite_entries_str, w, h):
    return '\n'.join([
        "fileFormatVersion: 2",
        f"guid: {texture_guid}",
        "TextureImporter:",
        "  internalIDToNameTable: []",
        "  externalObjects: {}",
        "  serializedVersion: 13",
        "  mipmaps:",
        "    mipMapMode: 0",
        "    enableMipMap: 0",
        "    sRGBTexture: 1",
        "    linearTexture: 0",
        "    fadeOut: 0",
        "    borderMipMap: 0",
        "    mipMapsPreserveCoverage: 0",
        "    alphaTestReferenceValue: 0.5",
        "    mipMapFadeDistanceStart: 1",
        "    mipMapFadeDistanceEnd: 3",
        "  bumpmap:",
        "    convertToNormalMap: 0",
        "    externalNormalMap: 0",
        "    heightScale: 0.25",
        "    normalMapFilter: 0",
        "    flipGreenChannel: 0",
        "  isReadable: 0",
        "  streamingMipmaps: 0",
        "  streamingMipmapsPriority: 0",
        "  vTOnly: 0",
        "  ignoreMipmapLimit: 0",
        "  grayScaleToAlpha: 0",
        "  generateCubemap: 6",
        "  cubemapConvolution: 0",
        "  seamlessCubemap: 0",
        "  textureFormat: 1",
        f"  maxTextureSize: {max(w, h)}",
        "  textureSettings:",
        "    serializedVersion: 2",
        "    filterMode: 1",
        "    aniso: 1",
        "    mipBias: 0",
        "    wrapU: 1",
        "    wrapV: 1",
        "    wrapW: 1",
        "  nPOTScale: 0",
        "  lightmap: 0",
        "  compressionQuality: 50",
        "  spriteMode: 2",
        "  spriteExtrude: 1",
        "  spriteMeshType: 1",
        "  alignment: 7",
        "  spritePivot: {x: 0.5, y: 0}",
        "  spritePixelsToUnits: 64",
        "  spriteBorder: {x: 0, y: 0, z: 0, w: 0}",
        "  spriteGenerateFallbackPhysicsShape: 1",
        "  alphaUsage: 1",
        "  alphaIsTransparency: 1",
        "  spriteTessellationDetail: -1",
        "  textureType: 8",
        "  textureShape: 1",
        "  singleChannelComponent: 0",
        "  flipbookRows: 1",
        "  flipbookColumns: 1",
        "  maxTextureSizeSet: 0",
        "  compressionQualitySet: 0",
        "  textureFormatSet: 0",
        "  ignorePngGamma: 0",
        "  applyGammaDecoding: 0",
        "  swizzle: 50462976",
        "  cookieLightType: 0",
        "  platformSettings:",
        "  - serializedVersion: 4",
        "    buildTarget: DefaultTexturePlatform",
        f"    maxTextureSize: {max(w, h)}",
        "    resizeAlgorithm: 0",
        "    textureFormat: -1",
        "    textureCompression: 1",
        "    compressionQuality: 50",
        "    crunchedCompression: 0",
        "    allowsAlphaSplitting: 0",
        "    overridden: 0",
        "    ignorePlatformSupport: 0",
        "    androidETC2FallbackOverride: 0",
        "    forceMaximumCompressionQuality_BC6H_BC7: 0",
        "  spriteSheet:",
        "    serializedVersion: 2",
        "    sprites:",
        sprite_entries_str,
        "    outline: []",
        "    customData: ",
        "    physicsShape: []",
        "    bones: []",
        "    spriteID: ",
        "    internalID: 0",
        "    vertices: []",
        "    indices: ",
        "    edges: []",
        "    weights: []",
        "    secondaryTextures: []",
        "    spriteCustomMetadata:",
        "      entries: []",
        "    nameFileIdTable: {}",
        "  mipmapLimitGroupName: ",
        "  pSDRemoveMatte: 0",
        "  userData: ",
        "  assetBundleName: ",
        "  assetBundleVariant: ",
    ]) + '\n'


def make_anim(deco_base, sprite_refs, fps=3):
    n = len(sprite_refs)
    interval = 1.0 / fps
    stop_time = n * interval

    curve_lines = []
    mapping_lines = []
    for i, (internal_id, tex_guid) in enumerate(sprite_refs):
        t = i * interval
        curve_lines.append(f"    - time: {t:.8f}")
        curve_lines.append(f"      value: {{fileID: {internal_id}, guid: {tex_guid}, type: 3}}")
        mapping_lines.append(f"    - {{fileID: {internal_id}, guid: {tex_guid}, type: 3}}")

    curves = '\n'.join(curve_lines)
    mapping = '\n'.join(mapping_lines)

    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {deco_base}
  serializedVersion: 7
  m_Legacy: 0
  m_Compressed: 0
  m_UseHighQualityCurve: 1
  m_RotationCurves: []
  m_CompressedRotationCurves: []
  m_EulerCurves: []
  m_PositionCurves: []
  m_ScaleCurves: []
  m_FloatCurves: []
  m_PPtrCurves:
  - curve:
{curves}
    attribute: m_Sprite
    path:
    classID: 212
    script: {{fileID: 0}}
  m_SampleRate: {fps}
  m_WrapMode: 0
  m_Bounds:
    m_Center: {{x: 0, y: 0, z: 0}}
    m_Extent: {{x: 0, y: 0, z: 0}}
  m_ClipBindingConstant:
    genericBindings:
    - serializedVersion: 2
      path: 0
      attribute: 0
      script: {{fileID: 0}}
      typeID: 212
      customType: 23
      isPPtrCurve: 1
      isIntCurve: 0
      isSerializeReferenceCurve: 0
    pptrCurveMapping:
{mapping}
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {{fileID: 0}}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: {stop_time:.8f}
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: 1
    m_LoopBlend: 0
    m_LoopBlendOrientation: 0
    m_LoopBlendPositionY: 0
    m_LoopBlendPositionXZ: 0
    m_KeepOriginalOrientation: 0
    m_KeepOriginalPositionY: 1
    m_KeepOriginalPositionXZ: 0
    m_HeightFromFeet: 0
    m_Mirror: 0
  m_EditorCurves: []
  m_EulerEditorCurves: []
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events: []
"""


def make_controller(deco_base, name, anim_guid):
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!91 &9100000
AnimatorController:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {deco_base}
  serializedVersion: 5
  m_AnimatorParameters: []
  m_AnimatorLayers:
  - serializedVersion: 5
    m_Name: Base Layer
    m_StateMachine: {{fileID: 1107000000}}
    m_Mask: {{fileID: 0}}
    m_Motions: []
    m_Behaviours: []
    m_BlendingMode: 0
    m_SyncedLayerIndex: -1
    m_DefaultWeight: 0
    m_IKPass: 0
    m_SyncedLayerAffectsTiming: 0
    m_Controller: {{fileID: 9100000}}
--- !u!1107 &1107000000
AnimatorStateMachine:
  serializedVersion: 6
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: Base Layer
  m_ChildStates:
  - serializedVersion: 1
    m_State: {{fileID: 1102000000}}
    m_Position: {{x: 300, y: 120, z: 0}}
  m_ChildStateMachines: []
  m_AnyStateTransitions: []
  m_EntryTransitions: []
  m_StateMachineTransitions: {{}}
  m_StateMachineBehaviours: []
  m_AnyStatePosition: {{x: 50, y: 20, z: 0}}
  m_EntryPosition: {{x: 50, y: 120, z: 0}}
  m_ExitPosition: {{x: 800, y: 120, z: 0}}
  m_ParentStateMachinePosition: {{x: 800, y: 20, z: 0}}
  m_DefaultState: {{fileID: 1102000000}}
--- !u!1102 &1102000000
AnimatorState:
  serializedVersion: 6
  m_ObjectHideFlags: 1
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}_Anim
  m_Speed: 1
  m_CycleOffset: 0
  m_Transitions: []
  m_StateMachineBehaviours: []
  m_Position: {{x: 50, y: 50, z: 0}}
  m_IKOnFeet: 0
  m_WriteDefaultValues: 1
  m_Mirror: 0
  m_SpeedParameterActive: 0
  m_MirrorParameterActive: 0
  m_CycleOffsetParameterActive: 0
  m_TimeParameterActive: 0
  m_Motion: {{fileID: 7400000, guid: {anim_guid}, type: 2}}
  m_Tag:
  m_SpeedParameter:
  m_MirrorParameter:
  m_CycleOffsetParameter:
  m_TimeParameter:
"""


# --- Main ---

for src_stem, name, cols, rows, frame_count in CONFIGS:
    deco_base = f'Facility_Deco_{name}'
    src_path = f'{src_dir}/{src_stem}.png'

    sheet = Image.open(src_path).convert('RGBA')
    sw, sh = sheet.size
    cell_w = sw // cols
    cell_h = sh // rows

    # Copy sheet to dst (rename Eco->Deco)
    dst_png = f'{dst_dir}/{deco_base}.png'
    sheet.save(dst_png, 'PNG')

    # Build sprite slice list: (frame_num, col, row) for valid frames
    slices = []
    frame_num = 1
    for row in range(rows):
        for col in range(cols):
            if frame_num > frame_count:
                break
            x = col * cell_w
            y = row * cell_h  # top-left origin
            slices.append((frame_num, x, y, cell_w, cell_h))
            frame_num += 1

    # Generate sprite entries for meta
    texture_guid = uuid.uuid4().hex
    sprite_entries = []
    internal_ids = []
    for fn, x, y, w, h in slices:
        sprite_id = uuid.uuid4().hex
        # Use large unique integers for internalID (Unity style)
        internal_id = int(uuid.uuid4().hex[:15], 16) % (10**18)
        internal_ids.append(internal_id)
        entry = make_sprite_entry(f'{deco_base}_{fn}', x, y, w, h, sh, sprite_id, internal_id)
        sprite_entries.append(entry)

    sprite_entries_str = '\n'.join(sprite_entries)
    meta_content = make_meta_multiple(texture_guid, sprite_entries_str, sw, sh)
    with open(f'{dst_png}.meta', 'w') as f:
        f.write(meta_content)

    print(f'{deco_base}.png: {sw}x{sh}, {len(slices)} frames, cell={cell_w}x{cell_h}')
    for fn, x, y, w, h in slices:
        print(f'  frame{fn}: x={x} y={y} w={w} h={h}')

    # .anim
    sprite_refs = [(internal_ids[i], texture_guid) for i in range(len(slices))]
    anim_guid = uuid.uuid4().hex
    anim_path = f'{dst_dir}/{deco_base}.anim'
    with open(anim_path, 'w') as f:
        f.write(make_anim(deco_base, sprite_refs))
    with open(f'{anim_path}.meta', 'w') as f:
        f.write(f"fileFormatVersion: 2\nguid: {anim_guid}\nNativeFormatImporter:\n  externalObjects: {{}}\n  mainObjectFileID: 7400000\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n")

    # .controller
    ctrl_guid = uuid.uuid4().hex
    ctrl_path = f'{dst_dir}/{deco_base}.controller'
    with open(ctrl_path, 'w') as f:
        f.write(make_controller(deco_base, name, anim_guid))
    with open(f'{ctrl_path}.meta', 'w') as f:
        f.write(f"fileFormatVersion: 2\nguid: {ctrl_guid}\nNativeFormatImporter:\n  externalObjects: {{}}\n  mainObjectFileID: 9100000\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n")

    print(f'  -> {deco_base}.anim + .controller created\n')

print('All done.')
