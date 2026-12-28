"""Offline smoke tests on public Google MediaPipe images. Never opens any devices."""

from pathlib import Path
from time import perf_counter_ns

import cv2
import mediapipe as mp
import numpy as np

V = mp.tasks.vision
WARMUP = 15
SAMPLES = 100


def measure(operation):
    elapsed = []
    for i in range(WARMUP + SAMPLES):
        start = perf_counter_ns()
        result = operation(i)
        elapsed.append((perf_counter_ns() - start) * 1e-6)
    median, p95 = np.percentile(elapsed[WARMUP:], [50, 95])
    print(f"p50={median:.2f} ms p95={p95:.2f} ms", flush=True)
    return result


def run_task(kind, filename, image, **options):
    config = getattr(V, kind + "LandmarkerOptions")(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(filename) + ".task"),
        running_mode=V.RunningMode.VIDEO,
        **options,
    )
    frame = mp.Image.create_from_file(image + ".jpg")
    print(kind, filename, image, frame.width, frame.height, options)
    with getattr(V, kind + "Landmarker").create_from_options(config) as task:
        result = measure(lambda i: task.detect_for_video(frame, (i + 1) * 33))
        if kind == "Face":
            print(
                "face:",
                len(result.face_landmarks[0]),
                "matrix:",
                result.facial_transformation_matrixes[0].shape,
            )
            if options["output_face_blendshapes"]:
                shapes = {v.category_name: v.score for v in result.face_blendshapes[0]}
                print(
                    len(shapes),
                    "blink:",
                    shapes["eyeBlinkLeft"],
                    shapes["eyeBlinkRight"],
                )
        if kind == "Hand":
            print("hands:", [len(hand) for hand in result.hand_world_landmarks])
        if kind == "Pose":
            print("pose:", len(result.pose_world_landmarks[0]))
        if kind == "Holistic":
            print(
                "face, pose, left, right:",
                [
                    len(getattr(result, f + "_landmarks") or [])
                    for f in ("face", "pose", "left_hand", "right_hand")
                ],
            )
    return result


def baseline():
    print("MediaPipe", mp.__version__)
    for shapes in (False, True):
        run_task(
            "Face",
            "face_landmarker",
            "portrait",
            output_face_blendshapes=shapes,
            output_facial_transformation_matrixes=True,
        )
    run_task(
        "Hand",
        "hand_landmarker",
        "right_hands",
        num_hands=2,
        min_hand_detection_confidence=0.7,
        min_hand_presence_confidence=0.7,
        min_tracking_confidence=0.7,
    )
    for size in ("lite", "full", "heavy"):
        run_task("Pose", "pose_landmarker_" + size, "pose")
    run_task(
        "Holistic",
        "holistic_landmarker",
        "male_full_height_hands",
        min_hand_landmarks_confidence=0.7,
        min_face_detection_confidence=0.7,
        min_pose_detection_confidence=0.6,
    )


def pose_input(img, width, height):
    h, w = img.shape[:2]
    scale = min(width / w, height / h) / 1.25
    transform = np.float32(
        [[scale, 0, (width - w * scale) / 2], [0, scale, (height - h * scale) / 2]]
    )
    crop = cv2.warpAffine(img, transform, (width, height))
    tensor = (
        crop[:, :, ::-1] - np.float32([123.675, 116.28, 103.53])
    ) / np.float32([58.395, 57.12, 57.375])
    return np.ascontiguousarray(tensor.transpose(2, 0, 1)[None]), transform


def onnx_test(provider, archives):
    from zipfile import ZipFile

    import onnxruntime as ort

    print("ONNX Runtime", ort.__version__, provider)
    for archive in archives:
        with ZipFile(archive) as z:
            (name,) = [f for f in z.namelist() if f.endswith(".onnx")]
            data = z.read(name)
        session = ort.InferenceSession(data, providers=[provider])
        session.disable_fallback()
        if session.get_providers()[0] != provider:
            raise RuntimeError(session.get_providers())
        (inp,) = session.get_inputs()
        print(archive, inp.name, inp.shape, [o.shape for o in session.get_outputs()])
        _, _, height, width = inp.shape
        img = cv2.imread(
            "right_hands.jpg"
            if archive.startswith("rtmpose")
            else "male_full_height_hands.jpg"
        )
        if archive.startswith("rtmpose"):
            img = img[:, : img.shape[1] // 2]
        # One fixed ROI only: no detection, tracking or temporal smoothing.
        tensor, _ = pose_input(img, width, height)
        inputs = {inp.name: tensor}
        outputs = measure(lambda i, model=session: model.run(None, inputs))
        assert all(np.isfinite(v).all() for v in outputs)
        print("finite outputs:", [v.shape for v in outputs])
        del session


def face_rois():
    frame = mp.Image.create_from_file("portrait.jpg")
    image = cv2.imread("portrait.jpg")
    options = V.FaceLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path="face_landmarker.task")
    )
    with V.FaceLandmarker.create_from_options(options) as task:
        points = task.detect(frame).face_landmarks[0]
    xy = np.asarray([(p.x * frame.width, p.y * frame.height) for p in points])

    def crop(indices, scale, size):
        pts = xy[indices]
        center = (pts.min(axis=0) + pts.max(axis=0)) * 0.5
        side = int(scale * np.ptp(pts, axis=0).max())
        roi = cv2.getRectSubPix(image, (side, side), tuple(center))
        return cv2.resize(roi, (size, size))

    head = crop(slice(None), 1.2, 224)
    eyes = [crop(indices, 1.4, 32) for indices in ([33, 133], [362, 263])]
    return head, eyes


def facial_onnx(provider):
    from zipfile import ZipFile
    from tempfile import TemporaryDirectory
    import onnxruntime as ort

    def session(path):
        result = ort.InferenceSession(str(path), providers=[provider])
        result.disable_fallback()
        if result.get_providers()[0] != provider:
            raise RuntimeError(result.get_providers())
        return result

    def tensor(img):
        return np.ascontiguousarray(img.transpose(2, 0, 1)[None], np.float32)

    head, eyes = face_rois()
    eye_session = session("open_closed_eye.onnx")
    eye_feed = [
        {eye_session.get_inputs()[0].name: (tensor(crop) - 127) / 255} for crop in eyes
    ]
    print(provider, "eye pair")
    scores = measure(
        lambda i: [eye_session.run(None, feed)[0].reshape(-1) for feed in eye_feed]
    )
    assert all(np.isfinite(v).all() and np.isclose(v.sum(), 1) for v in scores)
    print("raw eye class probabilities", scores)

    with TemporaryDirectory() as tmp, ZipFile("sixd.zip") as archive:
        for ext in ("onnx", "data"):
            member = "pose_estimator." + ext
            (Path(tmp) / member).write_bytes(
                archive.read("sixd_repnet-onnx-float/pose_estimator_onnx/" + member)
            )
        network = session(Path(tmp) / "pose_estimator.onnx")
        feed = {"image": tensor(head[:, :, ::-1]) / 255}
        print(provider, "SixDRepNet head ROI")
        matrix = measure(lambda i, model=network: model.run(None, feed)[0][0])
        print("rotation determinant", np.linalg.det(matrix))
        assert np.allclose(matrix.T @ matrix, np.eye(3), atol=0.005)
        assert np.isclose(np.linalg.det(matrix), 1, atol=0.005)
        del network


if __name__ == "__main__":
    import argparse
    import hashlib
    import json

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--cuda", action="store_true", help="Also measure ONNX Runtime with CUDA EP"
    )
    args = parser.parse_args()
    manifest = Path(__file__).with_name("fixtures.json")
    for name, record in json.loads(manifest.read_text(encoding="utf-8")).items():
        with Path(name).open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != record["sha256"]:
                raise ValueError("Wrong fixture: " + name)
    baseline()
    for provider in (
        ["CUDAExecutionProvider", "CPUExecutionProvider"]
        if args.cuda
        else ["CPUExecutionProvider"]
    ):
        onnx_test(provider, ["rtmpose-m-hand.zip", "rtmw.zip"])
        facial_onnx(provider)
