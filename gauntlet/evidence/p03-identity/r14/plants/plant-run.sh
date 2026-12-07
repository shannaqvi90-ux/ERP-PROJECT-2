#!/usr/bin/env bash
docker run --rm --name c-p03-identity-r14-plant-dotnet --network host -v /var/run/docker.sock:/var/run/docker.sock \
  -v /home/shan/critic/p03-identity-r14-plant:/src:ro -v /home/shan/evidence-staging/p03-identity/r14/plant-inside.sh:/plant-inside.sh:ro \
  -v /tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad/plant-out:/out -v erp-cache-nuget:/root/.nuget/packages -v c-p03-identity-r14-plant-work:/work \
  -e TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 -e ERP_TEST_DB_DIRECT=1 erp-toolbox:pw1.63.0-net10 bash /plant-inside.sh
echo "planted run exit $?"
