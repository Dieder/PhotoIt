"""Validate the compiled App Service settings deployment graph without Azure credentials."""

import copy
import json
from pathlib import Path
import shutil
import subprocess
import unittest


ROOT = Path(__file__).resolve().parent.parent


def verify_graph(template):
    resources = template["resources"]
    sites = [r for r in resources if r["type"].lower() == "microsoft.web/sites"]
    assert len(sites) == 1, "expected exactly one top-level web app"
    site = sites[0]
    assert "appSettings" not in site["properties"]["siteConfig"], "site PUT replaces preserved settings"
    assert not any(
        r["type"].lower() == "microsoft.web/sites/config" for r in resources
    ), "appsettings writer must not be in the list() evaluation scope"

    modules = [
        r for r in resources
        if r["type"].lower() == "microsoft.resources/deployments" and r["name"] == "app-settings"
    ]
    assert len(modules) == 1, "settings must be written by a separate nested deployment"
    module = modules[0]
    dependencies = " ".join(module.get("dependsOn", [])).lower()
    assert "microsoft.web/sites" in dependencies, "list() must run after site creation"
    assert "app-settings" not in " ".join(site.get("dependsOn", [])).lower(), "site must not depend on settings module"

    props = module["properties"]
    assert props["expressionEvaluationOptions"]["scope"] == "inner"
    prior = props["parameters"]["existingSettings"]["value"].lower()
    assert "list(" in prior and "/config/appsettings" in prior, "parent must read current app settings"
    assert "microsoft.web/sites" in prior, "read must target the provisioned site"
    inner = props["template"]
    assert inner["parameters"]["existingSettings"]["type"].lower() == "secureobject"
    assert inner["parameters"]["managedSettings"]["type"].lower() == "secureobject"
    assert "list(" not in json.dumps(inner).lower(), "nested appsettings writer must not list itself"
    writers = [r for r in inner["resources"] if r["type"].lower() == "microsoft.web/sites/config"]
    assert len(writers) == 1, "nested deployment must contain one appsettings writer"
    assert writers[0]["properties"].lower() == (
        "[union(parameters('existingsettings'), parameters('managedsettings'))]"
    ), "managed settings must override, not replace, prior settings"
    assert not writers[0].get("dependsOn"), "nested writer must not depend on itself"


class AppSettingsContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        executable = shutil.which("az")
        if not executable:
            raise RuntimeError("Azure CLI with Bicep is required for this contract test")
        args = [executable, "bicep", "build", "--file", str(ROOT / "infra" / "main.bicep"), "--stdout"]
        result = subprocess.run(args, cwd=ROOT, capture_output=True, text=True, check=True)
        cls.template = json.loads(result.stdout)

    def test_graph_avoids_self_reference_and_preserves_existing_settings(self):
        verify_graph(self.template)

    def test_rejects_self_list_regression_in_compiled_writer(self):
        mutated = copy.deepcopy(self.template)
        module = next(r for r in mutated["resources"] if r.get("name") == "app-settings")
        writer = module["properties"]["template"]["resources"][0]
        writer["properties"] = "[union(list(resourceId('Microsoft.Web/sites/config', 'site', 'appsettings'), '2023-12-01').properties, parameters('managedSettings'))]"
        with self.assertRaisesRegex(AssertionError, "must not list itself"):
            verify_graph(mutated)

    def test_linkedin_optional_and_existing_managed_contract(self):
        module = next(r for r in self.template["resources"] if r.get("name") == "app-settings")
        managed = module["properties"]["parameters"]["managedSettings"]["value"].lower()
        for key in (
            "google__clientid", "google__clientsecret", "visionengine__baseurl",
            "visionengine__scope", "visionengine__tenantid", "visionengine__clientid",
            "visionengine__clientsecret", "linkedin__clientid", "linkedin__clientsecret",
        ):
            self.assertIn(key, managed)
        self.assertIn("not(empty(parameters('linkedinclientid')))", managed)
        self.assertIn("not(empty(parameters('linkedinclientsecret')))", managed)
        self.assertEqual(self.template["parameters"]["linkedInClientSecret"]["type"].lower(), "securestring")

    def test_photo_blob_cors_matches_browser_uploader(self):
        service = next(
            r for r in self.template["resources"]
            if r["type"].lower() == "microsoft.storage/storageaccounts/blobservices"
        )
        rules = service["properties"]["cors"]["corsRules"]
        self.assertEqual(len(rules), 1)
        rule = rules[0]
        self.assertEqual(len(rule["allowedOrigins"]), 1)
        origin = rule["allowedOrigins"][0].lower()
        self.assertIn("defaulthostname", origin)
        self.assertNotIn("*", origin)
        self.assertEqual(rule["allowedMethods"], ["PUT", "OPTIONS"])
        self.assertEqual(rule["allowedHeaders"], ["content-type", "x-ms-blob-type", "x-ms-version"])

    def test_cd_passes_both_linkedin_parameters_and_checks_pair(self):
        workflow = (ROOT / ".github" / "workflows" / "cd.yml").read_text(encoding="utf-8")
        for fragment in (
            "python3 infra/test_app_settings_contract.py",
            "vars.LINKEDIN__CLIENT_ID", "secrets.LINKEDIN__CLIENT_SECRET",
            'linkedInClientId="$LINKEDIN_CLIENT_ID"', 'linkedInClientSecret="$LINKEDIN_CLIENT_SECRET"',
            '[ -n "$LINKEDIN_CLIENT_ID" ] && [ -z "$LINKEDIN_CLIENT_SECRET" ]',
            '[ -z "$LINKEDIN_CLIENT_ID" ] && [ -n "$LINKEDIN_CLIENT_SECRET" ]',
        ):
            self.assertIn(fragment, workflow)


if __name__ == "__main__":
    unittest.main()
