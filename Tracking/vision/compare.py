"""Four public photos with synthetic motion, not independent video or 3D ground truth."""

import argparse
import hashlib
import json
import struct
from contextlib import ExitStack
from pathlib import Path
from time import perf_counter
from zipfile import ZipFile

import cv2
import mediapipe as mp
import numpy as np
import onnxruntime as ort

from benchmark import V, pose_input

# Source pixels; anatomical L,R shoulder, L,R elbow, L,R wrist. Labelled by eye.
LABELS = {
    "male_full_height_hands.jpg": [
        (399, 270),
        (259, 273),
        (448, 394),
        (224, 408),
        (381, 399),
        (155, 497),
    ],
    "pose.jpg": [
        (540, 322),
        (449, 327),
        (621, 323),
        (367, 314),
        (703, 314),
        (287, 307),
    ],
}


def transform_points(i, w, h, points):
    t = 2 * np.pi * i / 30
    transform = cv2.getRotationMatrix2D(
        (w / 2, h / 2), 8 * np.sin(t), 1 + 0.08 * np.sin(2 * t)
    )
    transform[:, 2] += [0.06 * w * np.sin(t), 0.03 * h * np.sin(2 * t)]
    return transform, cv2.transform(np.float32([points]), transform)[0]


def sequence(source, points):
    h, w = source.shape[:2]
    for i in range(60):
        transform, xy = transform_points(i, w, h, points)
        image = cv2.warpAffine(source, transform, (w, h))
        if points[0] != (0, 0) and 30 <= i < 45:
            cv2.circle(
                image, tuple(xy[2].astype(int)), round(0.07 * min(w, h)), (120,) * 3, -1
            )
        yield image, xy, "occluded" if 30 <= i < 45 else "clear"


def detect_rtmw(session, frame):
    tensor, transform = pose_input(frame, 288, 384)
    xs, ys = session.run(None, {"input": tensor})
    xy = np.stack((xs.argmax(-1), ys.argmax(-1)), axis=-1).astype(np.float32) / 2
    xy = cv2.transform(xy, cv2.invertAffineTransform(transform))[0]
    score = np.minimum(xs.max(-1), ys.max(-1))[0]
    inside = ((xy >= 0) & (xy < frame.shape[1::-1])).all(axis=1)
    score[~inside] = 0
    return xy[5:11], score


def arm_errors(gt, predicted):
    delta = predicted[2:4] - predicted[:2]
    truth = gt[2:4] - gt[:2]
    a = np.arctan2(delta[:, 1], delta[:, 0]) - np.arctan2(truth[:, 1], truth[:, 0])
    angle = np.abs(np.degrees(np.arctan2(np.sin(a), np.cos(a))))
    d = np.linalg.norm(predicted - gt, axis=1)
    return np.r_[d, 0.1 * np.linalg.norm(gt[0] - gt[1]), angle]


def report(series):
    errors = np.array(series)
    print(
        f"valid={np.isfinite(errors[:, :6]).sum()}/{errors[:, :6].size}; "
        f"elbow MAE={np.nanmean(errors[:, 2:4]):.2f}px; wrist MAE={np.nanmean(errors[:, 4:6]):.2f}px; "
        f"PCK@0.10 shoulder-span={np.mean(errors[:, :6] <= errors[:, 6:7]):.1%}; "
        f"arm angle MAE={np.nanmean(errors[:, 7:]):.2f}deg"
    )


def usable(points, count):
    return (
        len(points or []) == count
        and np.isfinite([[p.x, p.y, p.z] for p in points]).all()
    )


def coverage(face, hand, whole, scores):
    shape = (
        {c.category_name: c.score for c in face.face_blendshapes[0]}
        if face.face_blendshapes
        else {}
    )
    look = [
        "eyeLook" + d + s
        for s in ("Left", "Right")
        for d in ("Up", "Down", "In", "Out")
    ]
    eyes = ["eyeBlinkLeft", "eyeBlinkRight"]
    matrix = face.facial_transformation_matrixes
    return {
        "face478": bool(face.face_landmarks and usable(face.face_landmarks[0], 478)),
        "head4x4": bool(
            matrix and matrix[0].shape == (4, 4) and np.isfinite(matrix[0]).all()
        ),
        "shapes52": len(shape) == 52 and np.isfinite(list(shape.values())).all(),
        "blink2": all(np.isfinite(shape.get(k, np.nan)) for k in eyes),
        "look8": all(np.isfinite(shape.get(k, np.nan)) for k in look),
        "mouth": all(
            k in shape
            for k in (
                "jawOpen",
                "mouthFunnel",
                "mouthPucker",
                "mouthSmileLeft",
                "mouthSmileRight",
            )
        ),
        "hand3D": sum(usable(pts, 21) for pts in (hand.hand_world_landmarks or [])),
        "hol.face478": usable(whole.face_landmarks, 478),
        "hol.pose3D": usable(whole.pose_world_landmarks, 33),
        "hol.hand3D": sum(
            usable(pts, 21)
            for pts in (
                whole.left_hand_world_landmarks,
                whole.right_hand_world_landmarks,
            )
        ),
        "rtmw.face68": np.all(scores[23:91] >= 0.5),
        "rtmw.hands2D": sum(bool(np.all(scores[k : k + 21] >= 0.5)) for k in (91, 112)),
    }


ASSETS = {
    "face_landmarker_v2_with_blendshapes.bytes": "b261925d4aad812b47a0e8d58c1baa1223270a5d1f663d78338bc881c003879d",
    "hand_landmarker.bytes": "32d1eab97e80a9a20edb29231e15301ce65abfd0fa9d41cf1757e0ecc8078a4e",
    "holistic_landmarker.bytes": "e2dab61191e2dcd0a15f943d8e3ed1dce13c82dfa597b9dd39f562975a50c3f8",
}


def check(path, expected):
    with path.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != expected:
            raise ValueError(path.name)


def create(kind, model, **options):
    config = getattr(V, kind + "LandmarkerOptions")(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(model)),
        running_mode=V.RunningMode.VIDEO,
        **options,
    )
    return getattr(V, kind + "Landmarker").create_from_options(config)


def replay_frame(stream, photo, index, w, h, face, whole):
    primary = face.facial_transformation_matrixes
    points = whole.face_landmarks or []
    roll = 8 * np.sin(2 * np.pi * index / 30)
    stream.write(
        struct.pack("<iiiif?i", photo, index, w, h, roll, bool(primary), len(points))
    )
    if primary:
        stream.write(np.asarray(primary[0], dtype="<f4").tobytes())
    stream.write(np.array([(p.x, p.y, p.z) for p in points], dtype="<f4").tobytes())


def hand_tip_error(frame, i, hand):
    # Manually marked fingertips on the back of two right hands, not 3D labels.
    labels = [
        (334, 179),
        (253, 332),
        (187, 367),
        (124, 346),
        (69, 297),
        (389, 205),
        (461, 50),
        (535, 15),
        (597, 36),
        (650, 85),
    ]
    height, w = frame.shape[:2]
    hands = sorted(hand.hand_landmarks or [], key=lambda h: h[0].x)
    if len(hands) != 2:
        return np.full(10, np.nan)
    tips = np.array(
        [(h[k].x * w, h[k].y * height) for h in hands for k in (4, 8, 12, 16, 20)]
    )
    return np.linalg.norm(tips - transform_points(i, w, height, labels)[1], axis=1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cuda", action="store_true")
    parser.add_argument(
        "--assets",
        type=Path,
        required=True,
        help="VMM StreamingAssets/MediaPipeTracker",
    )
    parser.add_argument(
        "--replay", type=Path, help="Write head inputs for headless C# replay"
    )
    args = parser.parse_args()
    manifest = json.loads(Path(__file__).with_name("fixtures.json").read_text("utf-8"))
    photos = [*LABELS, "portrait.jpg", "right_hands.jpg"]
    for name in [*photos, "rtmw.zip"]:
        check(Path(name), manifest[name]["sha256"])
    for name, sha in ASSETS.items():
        check(args.assets / name, sha)
    provider = "CUDAExecutionProvider" if args.cuda else "CPUExecutionProvider"
    with ZipFile("rtmw.zip") as archive:
        (model,) = [f for f in archive.namelist() if f.endswith(".onnx")]
        session = ort.InferenceSession(archive.read(model), providers=[provider])
    session.disable_fallback()
    if session.get_providers()[0] != provider:
        raise RuntimeError(session.get_providers())
    print(provider, "ORT", ort.__version__, "MP", mp.__version__)

    with ExitStack() as output:
        replay = output.enter_context(args.replay.open("xb")) if args.replay else None
        compare(session, args.assets, photos, replay)


def compare(session, assets, photos, replay):
    for photo, name in enumerate(photos):
        source = cv2.imread(name)
        h, w = source.shape[:2]
        results, times, counts, tip_errors = {}, [], {}, []
        labels = LABELS.get(name, [(0, 0)] * 6)
        with ExitStack() as stack:
            face_model, hand_model, whole_model = [assets / f for f in ASSETS]
            face_task = stack.enter_context(
                create(
                    "Face",
                    face_model,
                    output_face_blendshapes=True,
                    output_facial_transformation_matrixes=True,
                )
            )
            hand_task = stack.enter_context(
                create(
                    "Hand",
                    hand_model,
                    num_hands=2,
                    min_hand_detection_confidence=0.7,
                    min_hand_presence_confidence=0.7,
                    min_tracking_confidence=0.7,
                )
            )
            whole_task = stack.enter_context(
                create(
                    "Holistic",
                    whole_model,
                    min_hand_landmarks_confidence=0.7,
                    min_face_detection_confidence=0.7,
                    min_pose_detection_confidence=0.6,
                )
            )
            for i, (frame, gt, visibility) in enumerate(sequence(source, labels)):
                stamp = (i + 10) * 33
                start = perf_counter()
                rgb = mp.Image(
                    image_format=mp.ImageFormat.SRGB,
                    data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB),
                )
                if i == 0:
                    for k in range(10):
                        for task in (face_task, hand_task, whole_task):
                            task.detect_for_video(rgb, k * 33)
                        detect_rtmw(session, frame)
                    start = perf_counter()
                    rgb = mp.Image(
                        image_format=mp.ImageFormat.SRGB,
                        data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB),
                    )
                t0 = perf_counter()
                face = face_task.detect_for_video(rgb, stamp)
                t1 = perf_counter()
                hand = hand_task.detect_for_video(rgb, stamp)
                t2 = perf_counter()
                whole = whole_task.detect_for_video(rgb, stamp)
                t3 = perf_counter()
                xy, scores = detect_rtmw(session, frame)
                t4 = perf_counter()
                # Reuse each inference. Sum serial costs per input before taking percentiles.
                conversion = t0 - start
                f, hnd, hol, rt = t1 - t0, t2 - t1, t3 - t2, t4 - t3
                times.append(
                    np.array(
                        [
                            conversion + f,
                            conversion + f + hnd,
                            conversion + hol,
                            conversion + f + hol,
                            rt,
                            conversion + f + hol + rt,
                        ]
                    )
                    * 1000
                )
                for key, value in coverage(face, hand, whole, scores).items():
                    counts[key] = counts.get(key, 0) + int(value)
                if replay:
                    replay_frame(replay, photo, i, w, h, face, whole)
                if name == "right_hands.jpg":
                    tip_errors.append(hand_tip_error(frame, i, hand))
                if name == "portrait.jpg" and face.face_blendshapes:
                    shape = {c.category_name: c.score for c in face.face_blendshapes[0]}
                    for side in ("Left", "Right"):
                        counts["eyeOpen"] = counts.get("eyeOpen", 0) + int(
                            shape["eyeBlink" + side] < 0.35
                        )
                        counts["smile"] = counts.get("smile", 0) + int(
                            shape["mouthSmile" + side] > 0.5
                        )
                if name not in LABELS:
                    continue
                mp_xy = np.full((6, 2), np.nan)
                if whole.pose_landmarks:
                    mp_xy[:] = [(p.x * w, p.y * h) for p in whole.pose_landmarks[11:17]]
                xy[scores[5:11] < 0.5] = np.nan
                for method, predicted in [("Holistic", mp_xy), ("RTMW-x", xy)]:
                    results.setdefault((visibility, method), []).append(
                        arm_errors(gt, predicted)
                    )
        print(
            name, len(times), "frames;", " ".join(f"{k}={v}" for k, v in counts.items())
        )
        for k, method in enumerate(
            (
                "Face",
                "Face+Hand",
                "Holistic",
                "Face+Holistic",
                "RTMW",
                "Face+Holistic+RTMW",
            )
        ):
            p50, p95 = np.percentile(np.array(times)[:, k], [50, 95])
            print(f"{method}={p50:.2f}/{p95:.2f}ms", end=" ")
        print()
        if tip_errors:
            print(
                f"Hand fingertips: MAE={np.nanmean(tip_errors):.2f}px; PCK@20px={np.mean(np.array(tip_errors) <= 20):.1%}"
            )
        for key, series in results.items():
            print(name, *key, end=" ")
            report(series)


if __name__ == "__main__":
    main()
