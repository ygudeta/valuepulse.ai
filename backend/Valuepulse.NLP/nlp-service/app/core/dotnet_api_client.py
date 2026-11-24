import os
import requests
import ijson
from typing import Iterator, Dict
from dotenv import load_dotenv

load_dotenv()

class DotNetApiClient:
    def __init__(self):
        self.base_url = os.getenv("DOTNET_API_BASE_URL")
        if not self.base_url:
            raise ValueError("DOTNET_API_BASE_URL environment variable is not set.")
        
        self.headers = {"Accept": "application/json"}
        # In production, add service-to-service auth headers here

    def get_all_metadata_for_tenant(self, tenant_id: str) -> Iterator[Dict]:
        endpoint = f"{self.base_url}/api/v1/internal/metadata/{tenant_id}"
        
        try:
            print(f"INFO: Calling .NET API: GET {endpoint}")
            response = requests.get(endpoint, headers=self.headers, stream=True, timeout=300)
            response.raise_for_status()
            
            # Use ijson for robust, memory-efficient streaming of the JSON array
            for item in ijson.items(response.content, "item"):
                yield item
        except ijson.common.JSONError as e:
            print(f"ERROR: JSON parsing error for tenant '{tenant_id}': {e}")
            return iter(())
        except requests.exceptions.HTTPError as e:
            if e.response.status_code == 404:
                print(f"WARN: Tenant '{tenant_id}' not found in the metadata service.")
            else:
                print(f"ERROR: HTTP error fetching metadata for '{tenant_id}': {e}")
            return iter(())
        except requests.exceptions.RequestException as e:
            print(f"FATAL: Could not connect to the .NET metadata service at {self.base_url}. Error: {e}")
            return iter(())
