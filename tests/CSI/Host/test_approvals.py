import sys
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "src/CSI/Bridge"))
import datasets
import replay
from study_access import Rejected


class ApprovalChecks(unittest.TestCase):
    def test_exact_grants(self):
        study = Mock()
        models = {"v1": "a" * 64, "v2": "b" * 64}
        with patch.object(replay, "approvals", return_value=models) as check:
            datasets.check_models(study, {"split": "test", "models": models})
            check.assert_called_once_with(study, "test")
            study.check.assert_called_once()
            for changed in ({}, {"v2": models["v2"]}, dict(models, v1="c" * 64)):
                check.return_value = changed
                with self.assertRaises(Rejected):
                    datasets.check_models(study, {"split": "test", "models": models})

    def test_schema(self):
        request = dict(id="a"*64, version="b"*64, offset=0, limit=4)
        datasets.validate("offline", "datasetDetails", request)
        extended = dict(request, split="validation", models={"v1": "a"*64})
        datasets.validate("offline", "datasetDetails", extended)
        for bad in (dict(request, models={}), dict(extended, models={}),
                    dict(extended, split="train"), dict(extended, split="check-v2"),
                    dict(extended, models={"v1":"x"*64}), dict(extended, models={"v3":"b"*64})):
            with self.assertRaises(Rejected):
                datasets.validate("offline", "datasetDetails", bad)


if __name__ == "__main__":
    unittest.main()
