//! One schema-driven frontend for two independently opted-in, trusted local processes.
use super::{Mirror, Reply};
use rmcp::{
    handler::server::wrapper::Parameters,
    schemars::{self, JsonSchema},
    tool, tool_router,
};
use serde::Deserialize;
use serde_json::{Value, json};

#[derive(Clone, Copy, Deserialize, JsonSchema)]
#[serde(rename_all = "lowercase")]
enum Backend {
    Unity,
    Wpf,
}

impl Backend {
    fn prefix(self) -> &'static str {
        match self {
            Self::Unity => "unity",
            Self::Wpf => "wpf",
        }
    }

    fn url(self, server: &Mirror) -> &str {
        match self {
            Self::Unity => &server.url,
            Self::Wpf => &server.wpf_url,
        }
    }

    fn split(id: &str) -> Result<(Self, &str), String> {
        let (prefix, key) = id
            .split_once('.')
            .ok_or("use a qualified ID from vmm_catalog")?;
        if key.is_empty() || key.len() > 512 || key.chars().any(char::is_control) {
            return Err("invalid control ID".into());
        }
        match prefix {
            "unity" => Ok((Self::Unity, key)),
            "wpf" => Ok((Self::Wpf, key)),
            _ => Err("unknown control backend".into()),
        }
    }
}

#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Browse {
    backend: Backend,
    /// Case-insensitive substring of an ID, for example Camera or Layout.
    contains: Option<String>,
}

#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Key {
    /// Exact ID returned by vmm_catalog, including the backend prefix.
    id: String,
}

#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Set {
    id: String,
    /// JSON value, not a string containing JSON. Use the catalog's type and bounds.
    value: Value,
}

#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Invoke {
    id: String,
    /// An object with named arguments documented by vmm_catalog.
    arguments: Option<serde_json::Map<String, Value>>,
}

fn validate(entry: &Value, value: &Value) -> Result<(), String> {
    let valid = match entry["type"].as_str() {
        Some("boolean") => value.is_boolean(),
        Some("integer") => value.is_i64() || value.is_u64(),
        Some("number") => value.is_number(),
        Some("string") => value.is_string(),
        Some("array") => value.is_array(),
        Some("object") => value.is_object(),
        _ => false,
    };
    if !valid {
        return Err("wrong value type for this control".into());
    }
    if let Some(n) = value.as_f64()
        && (entry["min"].as_f64().is_some_and(|min| n < min)
            || entry["max"].as_f64().is_some_and(|max| n > max))
    {
        return Err("value outside control range".into());
    }
    if entry["choices"]
        .as_array()
        .is_some_and(|choices| !choices.is_empty() && !choices.contains(value))
    {
        return Err("value is not an available choice".into());
    }
    Ok(())
}

// The camera query also returns avatar head metadata. Compare the pose
// actually reported by the backend, not the request's optional fields.
fn matches_readback(id: &str, expected: &Value, observed: &Value) -> bool {
    if id != "unity.SetCustomCameraPosition" {
        return expected == observed
            || expected
                .as_f64()
                .zip(observed.as_f64())
                .is_some_and(|(a, b)| a == b);
    }
    (0..6).all(|i| {
        let Some((a, b)) = expected["values"][i]
            .as_f64()
            .zip(observed["values"][i].as_f64())
        else {
            return false;
        };
        let delta = if i < 3 {
            a - b
        } else {
            (a - b + 180.0).rem_euclid(360.0) - 180.0
        };
        delta.abs() <= 0.001
    })
}

impl Mirror {
    async fn inventory(&self, backend: Backend) -> Result<Value, String> {
        let mut catalog = self.request(backend.url(self), "/catalog", None).await?;
        if !catalog["readOnly"].is_boolean()
            || !catalog["items"].as_array().is_some_and(|items| {
                items.iter().all(|item| {
                    item["id"].is_string()
                        && item["read"].is_boolean()
                        && item["write"].is_boolean()
                        && item["invoke"].is_boolean()
                })
            })
        {
            return Err("invalid control catalog".into());
        }
        if self.read_only || catalog["readOnly"] == true {
            catalog["readOnly"] = true.into();
            for item in catalog["items"].as_array_mut().unwrap() {
                item["write"] = false.into();
                item["invoke"] = false.into();
            }
        }
        Ok(catalog)
    }

    async fn control(&self, id: String, operation: &str, value: Value) -> Reply {
        let (backend, key) = Backend::split(&id)?;
        let catalog = self.inventory(backend).await?;
        let item = catalog["items"]
            .as_array()
            .unwrap()
            .iter()
            .find(|v| v["id"] == key)
            .ok_or("control is not in the live catalog")?;
        if item[operation] != true {
            return Err("operation unavailable for this control or profile".into());
        }
        let (path, body) = match operation {
            "read" => ("/get", json!({"id":key})),
            "write" => {
                validate(item, &value)?;
                ("/set", json!({"id":key,"value":value}))
            }
            "invoke" => ("/invoke", json!({"id":key,"arguments":value})),
            _ => return Err("unknown operation".into()),
        };
        let base = backend.url(self);
        let mut reply = self.request(base, path, Some(body)).await?;
        if reply["id"] != key
            || reply.get("value").is_none()
            || (operation != "read"
                && (!reply["verified"].is_boolean() || !reply["verification"].is_string()))
        {
            return Err("backend response does not match request".into());
        }
        if operation == "write" && item["read"] == true {
            let after = self.request(base, "/get", Some(json!({"id":key}))).await;
            let observed = after
                .ok()
                .filter(|v| v["id"] == key && v.get("value").is_some());
            reply["readbackMatches"] = observed
                .as_ref()
                .is_some_and(|v| matches_readback(&id, &value, &v["value"]))
                .into();
            reply["readback"] = observed.map_or(Value::Null, |v| v["value"].clone());
            if reply["readbackMatches"] == false {
                reply["verified"] = false.into();
            }
        }
        reply["id"] = id.into();
        Ok(reply.to_string())
    }
}

#[tool_router(router = control_routes, vis = "pub(super)")]
impl Mirror {
    #[tool(
        description = "List one backend's live control IDs, operations, types, ranges, capability restrictions and action arguments. Use wpf for persistent settings and presets; unity for live scene controls."
    )]
    async fn vmm_catalog(&self, Parameters(p): Parameters<Browse>) -> Reply {
        let mut catalog = self.inventory(p.backend).await?;
        let search = p.contains.unwrap_or_default().to_lowercase();
        let items = catalog["items"].as_array_mut().unwrap();
        let total = items.len();
        items.retain(|item| {
            item["id"]
                .as_str()
                .is_some_and(|id| id.to_lowercase().contains(&search))
        });
        for item in items.iter_mut() {
            item["id"] = format!("{}.{}", p.backend.prefix(), item["id"].as_str().unwrap()).into();
        }
        catalog["total"] = total.into();
        Ok(catalog.to_string())
    }

    #[tool(
        description = "Snapshot readable settings for one backend. Unity observations are not evidence of a rendered frame. Filter by substring if desired."
    )]
    async fn vmm_snapshot(&self, Parameters(p): Parameters<Browse>) -> Reply {
        let mut snapshot = self.request(p.backend.url(self), "/snapshot", None).await?;
        if !snapshot["values"].is_object() {
            return Err("invalid snapshot".into());
        }
        let search = p.contains.unwrap_or_default().to_lowercase();
        for name in ["values", "sources"] {
            if let Some(values) = snapshot.get_mut(name).and_then(Value::as_object_mut) {
                *values = std::mem::take(values)
                    .into_iter()
                    .filter(|(id, _)| id.to_lowercase().contains(&search))
                    .map(|(id, value)| (format!("{}.{id}", p.backend.prefix()), value))
                    .collect();
            }
        }
        Ok(snapshot.to_string())
    }

    #[tool(description = "Read one live control by its exact vmm_catalog ID.")]
    async fn vmm_get(&self, Parameters(p): Parameters<Key>) -> Reply {
        self.control(p.id, "read", Value::Null).await
    }

    #[tool(
        description = "Set one typed control. Checks the live schema and re-reads a readable control. Inspect verified and readbackMatches; no automatic retries."
    )]
    async fn vmm_set(&self, Parameters(p): Parameters<Set>) -> Reply {
        self.control(p.id, "write", p.value).await
    }

    #[tool(
        description = "Run a named action from vmm_catalog with an arguments object. Inspect verification; accepted does not imply asynchronous completion."
    )]
    async fn vmm_invoke(&self, Parameters(p): Parameters<Invoke>) -> Reply {
        self.control(
            p.id,
            "invoke",
            Value::Object(p.arguments.unwrap_or_default()),
        )
        .await
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn verifies_equivalent_camera_angles_and_rejects_a_different_pose() {
        let id = "unity.SetCustomCameraPosition";
        let request = json!({"values":[0,1,2,0,-90,0]});
        let mut actual = json!({"values":[0.000001,1.0,2,0,270,0],"hasHeadPosition":true});
        assert!(matches_readback(id, &request, &actual));
        actual["values"][2] = 3.into();
        assert!(!matches_readback(id, &request, &actual));
        assert!(!matches_readback(id, &request, &json!({})));
    }

    #[test]
    fn validates_types_ranges_and_backend() {
        let spec = json!({"type":"integer","min":1,"max":179});
        assert!(validate(&spec, &json!(1)).is_ok());
        for bad in [json!(180), json!(0), json!(1.5), json!("2"), json!(true)] {
            assert!(validate(&spec, &bad).is_err());
        }
        assert!(Backend::split("wpf.Layout.CameraFov").is_ok());
        for bad in ["http://host/", "wpf.", "unity", "local.CameraFov"] {
            assert!(Backend::split(bad).is_err());
        }
    }
}
