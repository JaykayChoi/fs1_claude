package wdb

import (
	"fs1/cms"
	"fs1/common/dbe"
	"time"
)

type FServer struct {
	ServerId   cms.FServerId
	ClusterId  cms.FClusterId
	Population int
	CreatedDt  time.Time
}

func GetServers() ([]*FServer, error) {
	const query = `
	SELECT server_id, cluster_id, population, created_dt FROM servers ORDER BY server_id ASC
	`
	rows, err := gDbe.Query(query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	servers := make([]*FServer, 0)
	for rows.Next() {
		server := &FServer{}
		err = rows.Scan(&server.ServerId, &server.ClusterId, &server.Population, &server.CreatedDt)
		if err != nil {
			return nil, err
		}
		servers = append(servers, server)
	}

	return servers, rows.Err()
}

func CreateServer(server *FServer) error {
	batch := gDbe.NewImmedate()

	createServerBatch(server, batch)

	return batch.End()
}

func UpdateServerPopulation(server *FServer) error {
	const query = `
	UPDATE servers SET population = ?, updated_dt = CURRENT_TIMESTAMP() WHERE server_id = ?
	`
	return gDbe.ModifySingle(query, server.Population, server.ServerId)
}

func createServerBatch(server *FServer, batch dbe.IBatch) {
	const query = `
	INSERT INTO servers(server_id, cluster_id, population) VALUES(?, ?, ?)
	`

	batch.ModifySingle(query, server.ServerId, server.ClusterId, server.Population)
}
